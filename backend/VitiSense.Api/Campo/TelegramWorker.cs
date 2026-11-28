using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using VitiSense.Api.Data;

namespace VitiSense.Api.Campo;
public class TelegramWorker(IServiceScopeFactory scopes, IOptions<TelegramOptions> options, ITelegramTransport telegram, ILogger<TelegramWorker> logger, TelegramRuntime runtime) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var config = options.Value;
        // Identidad esperada, no se publica en enlaces hasta que getMe la confirme.
        var expectedBot = config.BotUsername.Trim().TrimStart('@');
        if (config.Mode is not ("Polling" or "Webhook")) {
            config.BotUsername = "";
            runtime.Set("DesactivadoConfiguracion","Telegram desactivado por configuracion (Mode).",simulated:config.Simulado);
            logger.LogInformation("Telegram desactivado por configuracion. No se realizaran conexiones externas."); return;
        }
        if (string.IsNullOrWhiteSpace(config.Token)) {
            config.BotUsername = "";
            runtime.Set("FaltaToken","Falta el token del bot en el servidor. El receptor no se ha iniciado.",simulated:config.Simulado);
            logger.LogWarning("Telegram: falta token; configura el almacen local de secretos del backend."); return;
        }
        if (config.Mode == "Webhook" && (config.WebhookSecret.Length < 32 || !config.PublicUrlValid)) {
            config.BotUsername = "";
            runtime.Set("ErrorConfiguracion","Webhook requiere secreto de 32+ caracteres y URL publica HTTPS.",simulated:config.Simulado); return;
        }
        while (!stoppingToken.IsCancellationRequested)
        {
            bool authenticated = false;
            config.BotUsername = ""; // Sin getMe vigente no se generan enlaces ni se muestra un bot activo.
            try
            {
                runtime.Set("Iniciando","Validando credenciales con getMe.",simulated:config.Simulado);
                var me = await telegram.Call("getMe",new JsonObject(),stoppingToken);
                var botId = me["id"]?.GetValue<long>() ?? 0;
                var username = me["username"]?.GetValue<string>() ?? "";
                if (botId <= 0 || me["is_bot"]?.GetValue<bool>() != true || string.IsNullOrWhiteSpace(username))
                    throw new TelegramDeliveryException(30,"CredencialesRechazadas");
                authenticated = true;
                if (!string.IsNullOrWhiteSpace(expectedBot) && !string.Equals(expectedBot,username,StringComparison.OrdinalIgnoreCase)) {
                    runtime.Set("ErrorConfiguracion","El token no corresponde al bot esperado; getMe devolvio otra identidad. Revisa la credencial.",true,simulated:config.Simulado);
                    await Task.Delay(30000,stoppingToken); continue;
                }
                config.BotUsername = username; // Nombre devuelto por getMe; solo ahora se usa en invitaciones y enlaces.
                var webhook = await telegram.Call("getWebhookInfo",new JsonObject(),stoppingToken);
                if (config.Mode == "Polling" && !string.IsNullOrEmpty(webhook["url"]?.GetValue<string>())) {
                    runtime.Set("ConflictoWebhook","Hay un webhook externo configurado. No se inicia polling ni se elimina el webhook o mensajes pendientes.",true,simulated:config.Simulado);
                    logger.LogWarning("Telegram: conflicto con webhook existente; no se cambia configuracion externa.");
                    await Task.Delay(30000,stoppingToken); continue;
                }
                // Exclusividad entre procesos locales incluso con distintas bases de datos.
                // El nombre usa ID publico del bot, nunca token; no se escriben credenciales en disco.
                var lockDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VitiSenseTarija","telegram-receivers");
                Directory.CreateDirectory(lockDir);
                FileStream localLease;
                try { localLease = new FileStream(Path.Combine(lockDir,$"bot-{botId}.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None); }
                catch (IOException) {
                    runtime.Set("ConflictoReceptor","Otro receptor local tiene el bloqueo de este bot.",true,simulated:config.Simulado);
                    await Task.Delay(5000,stoppingToken); continue;
                }
                using var localLock = localLease;
                using var bootstrap = scopes.CreateScope();
                var db = bootstrap.ServiceProvider.GetRequiredService<VitiSenseDbContext>();
                await using var lease = new NpgsqlConnection(db.Database.GetConnectionString()); await lease.OpenAsync(stoppingToken);
                await using var lockCmd = new NpgsqlCommand("SELECT pg_try_advisory_lock(hashtextextended(@bot,0))", lease);
                lockCmd.Parameters.AddWithValue("bot", "vitisense-bot-id:" + botId);
                if (await lockCmd.ExecuteScalarAsync(stoppingToken) is not true) {
                    runtime.Set("ConflictoReceptor","Otro receptor posee el bloqueo de este bot en PostgreSQL.",true,simulated:config.Simulado);
                    await Task.Delay(5000, stoppingToken); continue;
                }
                // Bloqueo de sesion: un consumidor por bot/BD; se libera al cerrar/perder esta conexion.
                while (!stoppingToken.IsCancellationRequested)
                {
                    await using (var heartbeat = new NpgsqlCommand("SELECT 1", lease)) await heartbeat.ExecuteScalarAsync(stoppingToken);
                    if (config.Mode == "Polling")
                    {
                        using var scope = scopes.CreateScope(); var services = scope.ServiceProvider;
                        var context = services.GetRequiredService<VitiSenseDbContext>();
                        var botKey = config.BotUsername.ToLowerInvariant();
                        var cursor = await context.TelegramCursores.FindAsync([botKey], stoppingToken);
                        if (cursor == null) { cursor = new() { Id = botKey }; context.TelegramCursores.Add(cursor); await context.SaveChangesAsync(stoppingToken); }
                        var currentWebhook = await telegram.Call("getWebhookInfo", new JsonObject(), stoppingToken);
                        if (!string.IsNullOrEmpty(currentWebhook["url"]?.GetValue<string>())) {
                            runtime.Set("ConflictoWebhook","Se detecto un webhook externo. Polling detenido sin eliminar configuracion ni pendientes.",true,simulated:config.Simulado); break;
                        }
                        // No bloquear otros 20 s entre respuestas pendientes de la conversacion.
                        // Se mantiene un unico receptor y el limite de un envio por segundo.
                        var hasReplies = await context.TelegramSalidas.AnyAsync(n => n.Estado == "Pendiente" && n.ProximoUtc <= DateTime.UtcNow, stoppingToken);
                        var updates = await telegram.Call("getUpdates", new JsonObject { ["offset"] = cursor.Offset, ["timeout"] = hasReplies ? 0 : 20, ["allowed_updates"] = new JsonArray("message", "callback_query") }, stoppingToken);
                        foreach (var update in updates.AsArray())
                        {
                            using var updateScope = scopes.CreateScope();
                            await updateScope.ServiceProvider.GetRequiredService<TelegramUpdateHandler>().Handle(update!);
                            cursor.Offset = update!["update_id"]!.GetValue<long>() + 1; await context.SaveChangesAsync(stoppingToken);
                        }
                        runtime.Poll(config.Simulado,updates.AsArray().Count > 0);
                    }
                    else runtime.Set("EsperandoWebhook","getMe valido; pendiente de comprobar entrega externa al webhook.",true,simulated:config.Simulado);
                    using (var scope = scopes.CreateScope())
                    {
                        var queue = scope.ServiceProvider.GetRequiredService<NotificationService>();
                        await queue.Collect(); await queue.DispatchOne(stoppingToken); await queue.DownloadOne(stoppingToken);
                    }
                    await Task.Delay(1000, stoppingToken); // <=1 envio/segundo; respeta tambien retry_after.
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (TelegramDeliveryException ex) {
                runtime.Set(ex.Codigo,ex.Codigo switch {
                    "CredencialesRechazadas" => "Telegram rechazo las credenciales del bot (getMe/API).",
                    "ConflictoReceptor" => "Telegram informa conflicto: otro getUpdates o webhook puede estar activo. No se descartan mensajes.",
                    "LimiteTelegram" => "Telegram limito las peticiones. Se respeta retry_after.",
                    _ => "No se pudo conectar con Telegram. Cola y avance conservados."
                },authenticated && ex.Codigo != "CredencialesRechazadas",simulated:config.Simulado);
                logger.LogWarning("Telegram: {Estado}. Se reintentara sin exponer secretos.",ex.Codigo);
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(5,ex.RetrySeconds)),stoppingToken);
            }
            catch { runtime.Set("ErrorConexion","Fallo de conexion o persistencia. No hay receptor confirmado; cola y avance conservados.",authenticated,simulated:config.Simulado); logger.LogWarning("Telegram temporalmente no disponible; cola y avance conservados."); await Task.Delay(5000, stoppingToken); }
        }
        runtime.Set("Detenido","Servicio receptor detenido.",simulated:config.Simulado);
    }
}
