using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using VitiSense.Api.Campo;
using VitiSense.Api.Data;

// Pruebas de integracion sin dependencias externas: datos y esquema propios, eliminados al terminar.
var apiDir = Environment.GetEnvironmentVariable("VITISENSE_API_DIR");
if (string.IsNullOrWhiteSpace(apiDir))
{
    // dotnet run cambia el directorio de trabajo al proyecto de pruebas: localizar la API
    // desde la dll referenciada evita depender de desde donde se lanzo la suite.
    var cursor = new DirectoryInfo(Path.GetDirectoryName(typeof(VitiSenseDbContext).Assembly.Location)!);
    while (cursor != null && !File.Exists(Path.Combine(cursor.FullName, "appsettings.Development.json")))
        cursor = cursor.Parent;
    apiDir = cursor?.FullName
        ?? Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "backend/VitiSense.Api"));
}
var settingsFile = Path.Combine(apiDir, "appsettings.Development.json");
var connection = Environment.GetEnvironmentVariable("VITISENSE_CHECK_CONNECTION");
if (string.IsNullOrWhiteSpace(connection))
{
    throw new InvalidOperationException("Configura VITISENSE_CHECK_CONNECTION hacia una base PostgreSQL exclusiva de pruebas. Nunca usar la base operativa.");
}
if (new NpgsqlConnectionStringBuilder(connection).Database == "vitisense_db")
    throw new InvalidOperationException("La suite no puede ejecutarse contra vitisense_db; usa una base separada.");
var schema = "vitisense_check_" + Guid.NewGuid().ToString("N");
var sandbox = new NpgsqlConnectionStringBuilder(connection) { SearchPath = schema, Pooling = false }.ConnectionString;
var options = new DbContextOptionsBuilder<VitiSenseDbContext>().UseNpgsql(sandbox).Options;
await using var db = new VitiSenseDbContext(options, new CampoScope());
var logs = new ConcurrentQueue<string>();
Process? server = null;
var checks = 0;
const string WebhookSecret = "secreto-local-de-pruebas-telegram-2026-minimo32";
long nextTelegramUpdate = 900000;
var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
var port = ((IPEndPoint)listener.LocalEndpoint).Port;
listener.Stop();
using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}"), Timeout = TimeSpan.FromSeconds(20) };

void Assert(bool valid, string message)
{
    if (!valid) throw new Exception(message);
    checks++;
    Console.WriteLine($"OK {checks}: {message}");
}

async Task StartServer(bool telegramSimulado = false)
{
    var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? Environment.ProcessPath!;
    var dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
    if (!string.Equals(Path.GetFileNameWithoutExtension(host), "dotnet", StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(dotnetRoot))
        host = Path.Combine(dotnetRoot, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
    logs.Enqueue($"SERVIDOR host={host} dll={typeof(VitiSenseDbContext).Assembly.Location} dir={apiDir}");
    var start = new ProcessStartInfo(host)
    {
        WorkingDirectory = apiDir,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false
    };
    start.ArgumentList.Add(typeof(VitiSenseDbContext).Assembly.Location);
    start.ArgumentList.Add("--urls");
    start.ArgumentList.Add(http.BaseAddress!.ToString());
    start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
    start.Environment["Database__Initialize"] = "true";
    start.Environment["ConnectionStrings__LocalPostgresConnection"] = sandbox;
    start.Environment["ConnectionStrings__SupabaseConnection"] = "YOUR_SUPABASE_PASSWORD";
    start.Environment.Remove("SUPABASE_CONNECTION_STRING");
    start.Environment.Remove("SUPABASE_DB_PASSWORD");
    // Telegram simulado: token falso, webhook con secreto local y transporte que nunca sale a Internet.
    foreach (var key in new[] { "Telegram__Token", "Telegram__BotUsername", "Telegram__Mode", "Telegram__WebhookSecret", "Telegram__PublicWebUrl", "Telegram__Simulado" })
        start.Environment.Remove(key);
    if (telegramSimulado)
    {
        start.Environment["Telegram__Token"] = "token-falso-solo-pruebas";
        start.Environment["Telegram__BotUsername"] = "vitisense_pruebas_bot";
        start.Environment["Telegram__Mode"] = "Webhook";
        start.Environment["Telegram__WebhookSecret"] = WebhookSecret;
        start.Environment["Telegram__PublicWebUrl"] = "https://ejemplo.invalid";
        start.Environment["Telegram__Simulado"] = "true";
    }
    server = new Process { StartInfo = start };
    server.OutputDataReceived += (_, e) => { if (e.Data != null) logs.Enqueue(e.Data); };
    server.ErrorDataReceived += (_, e) => { if (e.Data != null) logs.Enqueue(e.Data); };
    server.Start();
    server.BeginOutputReadLine();
    server.BeginErrorReadLine();
    for (var i = 0; i < 120; i++)
    {
        if (server.HasExited) throw new Exception("El servidor de pruebas se cerro. " + string.Join('\n', logs.TakeLast(20)));
        try
        {
            using var ready = await http.GetAsync("/swagger/v1/swagger.json");
            if (ready.IsSuccessStatusCode) return;
        }
        catch (HttpRequestException) { }
        await Task.Delay(500);
    }
    throw new Exception("Timeout al iniciar el servidor de pruebas.\n" + string.Join('\n', logs.TakeLast(30)));
}

async Task StopServer()
{
    if (server is { HasExited: false }) { server.Kill(true); await server.WaitForExitAsync(); }
    server?.Dispose();
    server = null;
}

async Task<JsonNode> Call(string method, string path, string? token = null, object? body = null, int expected = 200)
{
    using var request = new HttpRequestMessage(new HttpMethod(method), path);
    if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    if (body != null) request.Content = JsonContent.Create(body);
    using var response = await http.SendAsync(request);
    var text = await response.Content.ReadAsStringAsync();
    Assert((int)response.StatusCode == expected, $"{method} {path}: HTTP {expected}" + ((int)response.StatusCode == expected ? "" : $" (real {(int)response.StatusCode}: {text})"));
    return string.IsNullOrEmpty(text) ? new JsonObject() : JsonNode.Parse(text)!;
}

async Task<string> Login(string email, string password = "Tarija2026!") =>
    (await Call("POST", "/api/auth/login", body: new { email, password }))["token"]!.GetValue<string>();
static int Id(JsonNode node) => node["id"]!.GetValue<int>();
static int Count(JsonNode node) => node.AsArray().Count;

// --- Simulador de Telegram: updates ficticios, nunca mensajes a personas reales -----------------
async Task<JsonNode> TelegramRaw(JsonNode update, string? secret, int expected = 200)
{
    await Task.Delay(20); // separa CreadaUtc para poder leer el ultimo boton del outbox.
    using var request = new HttpRequestMessage(HttpMethod.Post, "/api/telegram/webhook");
    if (secret != null) request.Headers.Add("X-Telegram-Bot-Api-Secret-Token", secret);
    request.Content = new StringContent(update.ToJsonString(), Encoding.UTF8, "application/json");
    using var response = await http.SendAsync(request);
    var text = await response.Content.ReadAsStringAsync();
    Assert((int)response.StatusCode == expected, $"Webhook Telegram: HTTP {expected}" + ((int)response.StatusCode == expected ? "" : $" (real {(int)response.StatusCode}: {text})"));
    return string.IsNullOrEmpty(text) ? new JsonObject() : JsonNode.Parse(text)!;
}
Task<JsonNode> Telegram(JsonNode update, int expected = 200) => TelegramRaw(update, WebhookSecret, expected);
JsonObject TelegramPeer(long id) => new() { ["id"] = id, ["is_bot"] = false, ["first_name"] = "Operario de prueba" };
JsonObject TelegramChat(long id) => new() { ["id"] = id, ["type"] = "private" };
JsonNode TelegramMessage(long userId, string text, long? updateId = null) => new JsonObject
{
    ["update_id"] = updateId ?? nextTelegramUpdate++,
    ["message"] = new JsonObject { ["from"] = TelegramPeer(userId), ["chat"] = TelegramChat(userId), ["text"] = text }
};
JsonNode TelegramContact(long userId, string phone, long? contactUserId = null, bool forwarded = false, long? updateId = null)
{
    var message = new JsonObject
    {
        ["from"] = TelegramPeer(userId), ["chat"] = TelegramChat(userId),
        ["contact"] = new JsonObject { ["user_id"] = contactUserId ?? userId, ["phone_number"] = phone }
    };
    if (forwarded) message["forward_origin"] = new JsonObject { ["type"] = "user" };
    return new JsonObject { ["update_id"] = updateId ?? nextTelegramUpdate++, ["message"] = message };
}
JsonNode TelegramCallback(long userId, string data, long? updateId = null) => new JsonObject
{
    ["update_id"] = updateId ?? nextTelegramUpdate++,
    ["callback_query"] = new JsonObject
    {
        ["id"] = "cb-" + nextTelegramUpdate, ["from"] = TelegramPeer(userId), ["chat"] = TelegramChat(userId),
        ["data"] = data,
        ["message"] = new JsonObject { ["from"] = TelegramPeer(userId), ["chat"] = TelegramChat(userId), ["text"] = "" }
    }
};
JsonNode TelegramPhoto(long userId, string fileId) => new JsonObject
{
    ["update_id"] = nextTelegramUpdate++,
    ["message"] = new JsonObject
    {
        ["from"] = TelegramPeer(userId), ["chat"] = TelegramChat(userId),
        ["photo"] = new JsonArray(new JsonObject { ["file_id"] = fileId, ["file_size"] = 1024 })
    }
};
JsonNode TelegramLocation(long userId, double latitude, double longitude) => new JsonObject
{
    ["update_id"] = nextTelegramUpdate++,
    ["message"] = new JsonObject
    {
        ["from"] = TelegramPeer(userId), ["chat"] = TelegramChat(userId),
        ["location"] = new JsonObject { ["latitude"] = latitude, ["longitude"] = longitude }
    }
};
async Task<string> Boton(long chatId, string action)
{
    var rows = await db.TelegramSalidas.AsNoTracking()
        .Where(n => n.ChatId == chatId && n.Metodo == "sendMessage" && n.Payload.Contains(action))
        .OrderByDescending(n => n.CreadaUtc).ToListAsync();
    foreach (var row in rows)
    {
        var keyboard = JsonNode.Parse(row.Payload)?["reply_markup"]?["inline_keyboard"]?.AsArray();
        if (keyboard == null) continue;
        foreach (var line in keyboard)
        foreach (var button in line!.AsArray())
        {
            var data = button?["callback_data"]?.GetValue<string>();
            if (data != null && data.Contains("|" + action)) return data[..data.IndexOf('|')];
        }
    }
    throw new Exception("No aparecio el boton esperado: " + action);
}

try
{
    // Identificador generado exclusivamente con GUID, nunca con entrada del usuario.
    var createSchema = $"CREATE SCHEMA \"{schema}\"";
    await db.Database.ExecuteSqlRawAsync(createSchema);
    await db.Database.ExecuteSqlRawAsync(db.Database.GenerateCreateScript());
    // Simular una base existente sin el nuevo modulo: verificar CREATE TABLE de la migracion,
    // no solo el modelo EF. Exclusivamente en el esquema aleatorio de la base de pruebas.
    await db.Database.ExecuteSqlRawAsync("""
        DROP TABLE "EvaluacionesCalidad", "ControlesCalidad", "DestinosCosecha", "ProduccionesCosecha", "PerfilesCalidad", "AguaLecturas", "AguaPuntos", "CargosLaborales";
        """);
    // EnsureCreated no crea la tabla de historial; el servidor aplica la migracion aditiva.
    await db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS \"__EFMigrationsHistory\" (\"MigrationId\" text PRIMARY KEY, \"ProductVersion\" text NOT NULL)");
    // Simular el esquema anterior para verificar tambien la migracion no destructiva.
    await db.Database.ExecuteSqlRawAsync("""
        ALTER TABLE "Operarios" DROP COLUMN "UsuarioId" CASCADE;
        ALTER TABLE "Operarios" DROP COLUMN "ParcelaId" CASCADE;
        ALTER TABLE "Operarios" DROP COLUMN "FincaId" CASCADE;
        """);
    await StartServer();
    var admin = await Login("bodega@vitisense.bo");
    // Guardado del celular desde el formulario general, en el esquema aislado de pruebas.
    var telefonoForm = await Call("POST", "/api/operarios", admin, new {
        nombre = "Celular formulario", ci = "PHONE-FORM", cargo = "Regador", fincaId = 1,
        crearCuenta = true, email = "phone-form@example.test", password = "Tarija2026!", telefono = "+591 7123-4567"
    }, 201);
    var telefonoFormId = Id(telefonoForm);
    Assert((await Call("GET", "/api/operarios?fincaId=1", admin)).AsArray().Single(o => Id(o!) == telefonoFormId)!["telefono"]!.GetValue<string>() == "+59171234567", "Alta y recuperacion del celular normalizado desde el formulario");
    Assert(!await db.TelegramVinculos.AnyAsync(v => v.OperarioId == telefonoFormId && v.Activo), "Guardar celular no activa Telegram");
    foreach (var incorrecto in new[] { "123", "+59112345678", "+012345678", "+591712345678", "+591hola" }) {
        var errorPhone = await Call("PUT", $"/api/operarios/{telefonoFormId}", admin, new { nombre = "Celular formulario", ci = "PHONE-FORM", cargo = "Regador", fincaId = 1, telefono = incorrecto }, 400);
        Assert(errorPhone["campo"]!.GetValue<string>() == "telefono", "Error sencillo asociado al celular");
    }
    var phoneWorker = await Login("phone-form@example.test");
    await Call("PUT", $"/api/operarios/{telefonoFormId}", phoneWorker, new { nombre = "Celular formulario", ci = "PHONE-FORM", cargo = "Regador", fincaId = 1, telefono = "+59170000088" }, 403);
    Assert((await Call("GET", "/api/operarios", phoneWorker)).AsArray().All(o => o!["telefono"] == null), "El operario no recibe telefonos privados");
    var phoneSoporte = await Login("soporte@vitisense.bo");
    db.TelegramVinculos.Add(new TelegramVinculo { OperarioId = telefonoFormId, UsuarioId = telefonoForm["usuarioId"]!.GetValue<int>(), TelegramUserId = 91919999, TelegramChatId = 91919999 });
    await db.SaveChangesAsync();
    await Call("PUT", $"/api/operarios/{telefonoFormId}", phoneSoporte, new { nombre = "Celular formulario", ci = "PHONE-FORM", cargo = "Regador", fincaId = 1, telefono = "+591 7123-4568" });
    Assert(!await db.TelegramVinculos.AnyAsync(v => v.OperarioId == telefonoFormId && v.Activo), "Editar celular como soporte revoca el vinculo anterior sin activarlo");
    var phoneSaved = (await Call("GET", "/api/operarios?fincaId=1", admin)).AsArray().Single(o => Id(o!) == telefonoFormId)!;
    Assert(phoneSaved["telefono"]!.GetValue<string>() == "+59171234568" && phoneSaved["ci"]!.GetValue<string>() == "PHONE-FORM" && phoneSaved["email"]!.GetValue<string>() == "phone-form@example.test" && phoneSaved["tieneCuenta"]!.GetValue<bool>(), "Editar conserva CI, cargo, finca y cuenta individual");
    foreach (var endpoint in new[] { "/api/nodos?fincaId=1", "/api/gateways", "/api/dashboard/kpis-gerenciales?fincaId=1", "/api/insumos", "/api/lotes?fincaId=1", "/api/gateway/log-paquetes?limite=40&fincaId=1", "/api/dashboard/alertas-recientes?soloActivas=true&fincaId=1", "/api/ia/benchmark?fincaId=1", "/api/soporte/tickets" })
        await Call("GET", endpoint, admin);
    var parcelas = (await Call("GET", "/api/parcelas?fincaId=1", admin)).AsArray();
    var primera = parcelas[0]!.DeepClone();
    var primeraId = Id(primera);
    var otraParcelaId = Id(parcelas[1]!);
    var superficie = primera["hectareas"]!.GetValue<double>();
    primera["hectareas"] = superficie - 0.5;
    await Call("PUT", $"/api/parcelas/{primeraId}", admin, primera);
    var parcelaBody = new { fincaId = 1, nombre = "Cuartel de integracion", variedadUva = "Malbec", hectareas = 0.5, umbralHumedadMinPct = 37 };
    var nuevaParcela = await Call("POST", "/api/parcelas", admin, parcelaBody, 201);
    var parcelaId = Id(nuevaParcela);
    await Call("POST", "/api/parcelas", admin, parcelaBody, 409);
    await Call("POST", "/api/parcelas", admin, new { fincaId = 1, nombre = "Superficie excedida", variedadUva = "Syrah", hectareas = 0.1, umbralHumedadMinPct = 35 }, 400);
    await Call("POST", "/api/parcelas", admin, new { fincaId = 1, nombre = " ", variedadUva = "Syrah", hectareas = -1, umbralHumedadMinPct = 0 }, 400);

    var workerBody = new { nombre = "Operario Integracion A", ci = "CHECK-A", cargo = "Regador", fincaId = 1, parcelaId, crearCuenta = true, email = "check-a@example.test", password = "Integracion2026!" };
    var worker = await Call("POST", "/api/operarios", admin, workerBody, 201);
    var workerId = Id(worker);
    Assert(!worker.ToJsonString().Contains("password", StringComparison.OrdinalIgnoreCase), "No se exponen contrasenas ni hashes");
    await Call("POST", "/api/operarios", admin, workerBody, 409);
    await Call("POST", "/api/operarios", admin, new { nombre = "Duplicado email", ci = "CHECK-EMAIL", cargo = "Regador", fincaId = 1, crearCuenta = true, email = workerBody.email, password = workerBody.password }, 409);
    await Call("POST", "/api/operarios", admin, new { nombre = "Asignacion invalida", ci = "CHECK-BAD", cargo = "Regador", fincaId = 2, parcelaId, crearCuenta = true, email = "bad@example.test", password = workerBody.password }, 400);
    await Call("POST", "/api/auth/login", body: new { email = "bad@example.test", password = workerBody.password }, expected: 401);
    await Call("POST", "/api/operarios", admin, new { nombre = "Password corto", ci = "CHECK-SHORT", cargo = "Regador", fincaId = 1, crearCuenta = true, email = "short@example.test", password = "abc" }, 400);
    var workerB = await Call("POST", "/api/operarios", admin, new { nombre = "Operario B", ci = "CHECK-B", cargo = "Podador", fincaId = 1, parcelaId = otraParcelaId, crearCuenta = true, email = "check-b@example.test", password = workerBody.password }, 201);
    var workerC = await Call("POST", "/api/operarios", admin, new { nombre = "Operario C", ci = "CHECK-C", cargo = "Regador", fincaId = 2, crearCuenta = true, email = "check-c@example.test", password = workerBody.password }, 201);
    var sinCuenta = await Call("POST", "/api/operarios", admin, new { nombre = "Operario sin cuenta", ci = "CHECK-D", cargo = "Regador", fincaId = 1 }, 201);
    await Call("PUT", $"/api/operarios/{Id(sinCuenta)}", admin, new { nombre = "Operario con cuenta", ci = "CHECK-D", cargo = "Regador", fincaId = 1, crearCuenta = true, email = "check-d@example.test", password = workerBody.password });
    await Login("check-d@example.test", workerBody.password);
    await Call("PUT", $"/api/operarios/{Id(workerB)}", admin, new { nombre = "CI duplicado", ci = "CHECK-A", cargo = "Regador", fincaId = 1 }, 409);

    var order = await Call("POST", "/api/ordenes", admin, new { parcelaId, operarioAsignadoId = workerId, tipoLabor = "Poda", descripcionTarea = "Orden A", horasEstimadas = 1 }, 201);
    var orderB = await Call("POST", "/api/ordenes", admin, new { parcelaId = otraParcelaId, operarioAsignadoId = Id(workerB), tipoLabor = "Poda", descripcionTarea = "Orden B", horasEstimadas = 1 }, 201);
    await Call("POST", "/api/ordenes", admin, new { parcelaId = primeraId, operarioAsignadoId = workerId, descripcionTarea = "Asignacion incorrecta" }, 400);
    var token = await Login(workerBody.email, workerBody.password);
    Assert(Count(await Call("GET", "/api/fincas", token)) == 1, "Operario solo ve su finca");
    Assert(Count(await Call("GET", "/api/parcelas", token)) == 1, "Operario solo ve su parcela");
    Assert(Count(await Call("GET", "/api/parcelas?fincaId=2", token)) == 0, "No puede consultar parcelas de otra finca");
    Assert(Count(await Call("GET", "/api/operarios", token)) == 1, "No se exponen los CI de otros trabajadores");
    var ownOrders = await Call("GET", "/api/ordenes", token);
    Assert(Count(ownOrders) == 1 && Id(ownOrders[0]!) == Id(order), "Operario solo ve su orden asignada");
    await Call("POST", "/api/operarios", token, workerBody, 403);
    await Call("POST", "/api/parcelas", token, parcelaBody, 403);
    await Call("GET", "/api/ia/analisis-actual", token, expected: 403);
    await Call("POST", $"/api/ordenes/{Id(orderB)}/completar", token, new { }, 404);
    await Call("POST", "/api/labores", token, new { parcelaId = otraParcelaId, operarioId = workerId, tipoLabor = "Poda", horas = 1 }, 403);
    await Call("POST", $"/api/ordenes/{Id(order)}/completar", token, new { horasReales = 1 });
    var labores = await Call("GET", "/api/labores", token);
    Assert(Count(labores) == 1 && labores[0]!["operarioId"]!.GetValue<int>() == workerId, "Solo se devuelve la bitacora propia");
    Assert(labores[0]!["costoTotalBob"]!.GetValue<decimal>() == 0, "Costos ocultos al operario");
    await Call("POST", "/api/labores", token, new { parcelaId, operarioId = Id(workerB), tipoLabor = "Poda", horas = 1 }, 201);
    Assert((await db.Labores.AsNoTracking().OrderByDescending(l => l.Id).FirstAsync()).OperarioId == workerId,
        "El operario no puede ejecutar labores en nombre de otro");
    var tokenB = await Login("check-b@example.test", workerBody.password);
    Assert(Id((await Call("GET", "/api/parcelas", tokenB))[0]!) == otraParcelaId, "El alcance cambia correctamente entre usuarios");
    var tokenC = await Login("check-c@example.test", workerBody.password);
    Assert(Id((await Call("GET", "/api/fincas", tokenC))[0]!) == 2, "Otra cuenta accede solo a su finca diferente");
    Assert(Count(await Call("GET", "/api/fincas", admin)) == 3, "El administrador conserva acceso a todas las fincas");
    var sinSensores = (await Call("GET", "/api/ia/analisis-actual?fincaId=1", admin))["predicciones"]!.AsArray();
    Assert(!sinSensores.Any(p => p!["parcelaId"]!.GetValue<int>() == parcelaId), "La parcela sin telemetria no genera predicciones ficticias");

    // -------------------------------------------------------------------------
    // Telegram 100% simulado: webhook con secreto local, token falso y transporte
    // que no abre conexiones ni envia mensajes a personas reales.
    // -------------------------------------------------------------------------
    await StopServer();
    await StartServer(telegramSimulado: true);
    admin = await Login("bodega@vitisense.bo");
    token = await Login(workerBody.email, workerBody.password);
    const long telegramUserId = 910001;

    await Call("GET", "/api/campo/admin/estado", expected: 401);
    await Call("GET", "/api/campo/admin/operarios", token, expected: 403);
    await Call("PUT", $"/api/campo/admin/operarios/{workerId}/telefono", token, new { telefono = "+59170000000" }, 403);
    await Call("POST", $"/api/campo/admin/operarios/{workerId}/invitacion", token, expected: 403);
    await Call("GET", "/api/campo/admin/auditoria", token, expected: 403);
    var estadoTelegram = await Call("GET", "/api/campo/admin/estado", admin);
    Assert(!estadoTelegram["telegramActivo"]!.GetValue<bool>() && estadoTelegram["simulado"]!.GetValue<bool>() && estadoTelegram["modo"]!.GetValue<string>() == "Webhook",
        "El diagnostico nunca presenta el transporte simulado como Telegram real activo");
    var enlaces = await Call("GET", "/api/campo/enlaces", token);
    var enlaceBot = enlaces["telegram"]!.GetValue<string>();
    Assert(enlaceBot.StartsWith("https://t.me/vitisense_pruebas_bot", StringComparison.Ordinal) && !enlaceBot.Contains("token="),
        "El enlace publico del bot no contiene tokens ni JWT");

    var webhookSinSecreto = TelegramMessage(telegramUserId, "/menu");
    await TelegramRaw(webhookSinSecreto, null, 403);
    await TelegramRaw(webhookSinSecreto, "secreto-incorrecto", 403);

    await Call("PUT", $"/api/campo/admin/operarios/{workerId}/telefono", admin, new { telefono = "76345678" });
    var listaCampo = await Call("GET", "/api/campo/admin/operarios", admin);
    var filaOperario = listaCampo.AsArray().First(o => Id(o!) == workerId)!;
    Assert(filaOperario["telefono"]!.GetValue<string>() == "+59176345678", "El celular se normaliza a formato internacional en el servidor");
    await Call("PUT", $"/api/campo/admin/operarios/{workerId}/telefono", admin, new { telefono = "123" }, 400);
    await Call("PUT", $"/api/campo/admin/operarios/{workerId}/telefono", admin, new { telefono = "+59112345678" }, 400);

    var invitacion = await Call("POST", $"/api/campo/admin/operarios/{workerId}/invitacion", admin);
    var enlaceInvitacion = invitacion["enlace"]!.GetValue<string>();
    var tokenInvitacion = enlaceInvitacion.Split("?start=", 2)[1];
    Assert(!enlaceInvitacion.Contains("Bearer") && tokenInvitacion.Length == 48, "La invitacion se entrega una sola vez como enlace opaco");
    var invitacionDb = await db.TelegramInvitaciones.AsNoTracking().OrderByDescending(i => i.CreadaUtc).FirstAsync();
    Assert(invitacionDb.TokenHash == VitiSense.Api.Campo.CampoValidation.Hash(tokenInvitacion) && invitacionDb.TokenHash != tokenInvitacion,
        "En base de datos solo se guarda el hash SHA-256 de la invitacion");
    Assert((await db.TelegramVinculos.CountAsync(v => v.OperarioId == workerId && v.Activo)) == 0, "Generar una invitacion no vincula ningun chat");

    await Telegram(TelegramMessage(telegramUserId, "/start " + tokenInvitacion));
    await Telegram(TelegramContact(telegramUserId, "+59176345678", contactUserId: telegramUserId + 1));
    Assert(await db.CampoAuditoria.AnyAsync(a => a.Accion == "VinculacionRechazada" && a.Detalle == "ForeignContact"), "Diagnostico distingue contacto ajeno sin registrar el numero");
    Assert((await db.TelegramVinculos.CountAsync(v => v.OperarioId == workerId && v.Activo)) == 0, "Un contacto ajeno no modifica identidad ni vincula");
    await Telegram(TelegramContact(telegramUserId, "+59179999999"));
    Assert(await db.CampoAuditoria.AnyAsync(a => a.Accion == "VinculacionRechazada" && a.Detalle == "PhoneMismatch"), "Diagnostico distingue celular no coincidente, sin exigir coincidencia de nombre");
    Assert((await db.TelegramVinculos.CountAsync(v => v.OperarioId == workerId && v.Activo)) == 0, "Un telefono distinto al registrado no vincula");
    Assert((await db.TelegramInvitaciones.AsNoTracking().FirstAsync(i => i.Id == invitacionDb.Id)).UsadaUtc == null,
        "Los intentos fallidos no consumen la invitacion");
    var operariosAntes = await db.Operarios.CountAsync();
    await Telegram(TelegramContact(telegramUserId, "76345678", forwarded: true));
    Assert(await db.Operarios.CountAsync() == operariosAntes, "Compartir el contacto nunca crea ni edita operarios");
    await Telegram(TelegramContact(telegramUserId, "59176345678"));
    Assert((await db.TelegramVinculos.CountAsync(v => v.OperarioId == workerId && v.Activo && v.TelegramUserId == telegramUserId)) == 1,
        "El contacto propio validado consume la invitacion y crea un vinculo activo");
    Assert((await db.TelegramInvitaciones.AsNoTracking().FirstAsync(i => i.Id == invitacionDb.Id)).UsadaUtc != null, "La invitacion queda usada una sola vez");
    await Telegram(TelegramMessage(telegramUserId, "/start " + tokenInvitacion));
    Assert((await db.TelegramVinculos.CountAsync(v => v.OperarioId == workerId && v.Activo)) == 1, "Reutilizar la invitacion no crea otro vinculo");

    var salidasAntesDoble = await db.TelegramSalidas.CountAsync(n => n.ChatId == telegramUserId && n.Metodo == "sendMessage");
    var doblePulsacion = TelegramMessage(telegramUserId, "🧑‍🌾 Mi trabajo", 987654);
    await Telegram(doblePulsacion);
    var salidasTrasPrimera = await db.TelegramSalidas.CountAsync(n => n.ChatId == telegramUserId && n.Metodo == "sendMessage");
    await Telegram(doblePulsacion);
    Assert(salidasTrasPrimera > salidasAntesDoble && await db.TelegramSalidas.CountAsync(n => n.ChatId == telegramUserId && n.Metodo == "sendMessage") == salidasTrasPrimera,
        "La misma actualizacion de Telegram no genera respuestas duplicadas");

    await Call("PUT", $"/api/campo/admin/operarios/{workerId}/estado", admin, new { activo = false });
    await Telegram(TelegramMessage(telegramUserId, "🧑‍🌾 Mi trabajo"));
    Assert((await db.TelegramVinculos.CountAsync(v => v.OperarioId == workerId && v.Activo)) == 0, "Desactivar al operario revoca Telegram y bloquea sus eventos");
    await Call("PUT", $"/api/campo/admin/operarios/{workerId}/estado", admin, new { activo = true });
    var segundaInvitacion = await Call("POST", $"/api/campo/admin/operarios/{workerId}/invitacion", admin);
    var tokenSegunda = segundaInvitacion["enlace"]!.GetValue<string>().Split("?start=", 2)[1];
    await Telegram(TelegramMessage(telegramUserId, "/start " + tokenSegunda));
    await Telegram(TelegramContact(telegramUserId, "59176345678"));

    var invitacionVencida = await Call("POST", $"/api/campo/admin/operarios/{Id(workerB)}/invitacion", admin, expected: 400);
    Assert(invitacionVencida["mensaje"] != null, "No se puede invitar sin celular registrado");
    await Call("PUT", $"/api/campo/admin/operarios/{Id(workerB)}/telefono", admin, new { telefono = "76543210" });
    var invitacionB = await Call("POST", $"/api/campo/admin/operarios/{Id(workerB)}/invitacion", admin);
    var tokenBInv = invitacionB["enlace"]!.GetValue<string>().Split("?start=", 2)[1];
    var filaB = await db.TelegramInvitaciones.AsNoTracking().OrderByDescending(i => i.CreadaUtc).FirstAsync();
    await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"TelegramInvitaciones\" SET \"VenceUtc\"=now() - interval '1 minute' WHERE \"Id\"={filaB.Id}");
    await Telegram(TelegramMessage(telegramUserId + 2, "/start " + tokenBInv));
    var workerBId = Id(workerB);
    Assert((await db.TelegramVinculos.CountAsync(v => v.OperarioId == workerBId && v.Activo)) == 0, "Una invitacion vencida nunca vincula");

    // Ejecucion de una orden desde Telegram con materiales: descuento unico y sin lecturas inventadas.
    var insumo = (await Call("GET", "/api/insumos", admin)).AsArray().First(i => i!["stockActual"]!.GetValue<double>() > 5)!;
    var insumoId = Id(insumo);
    var stockAntes = insumo["stockActual"]!.GetValue<double>();
    var unidad = insumo["unidad"]!.GetValue<string>();
    var ordenTelegram = await Call("POST", "/api/ordenes", admin, new
    {
        parcelaId, operarioAsignadoId = workerId, tipoLabor = "Riego por Goteo",
        descripcionTarea = "Revisar riego desde Telegram", horasEstimadas = 1
    }, 201);
    var ordenTelegramId = Id(ordenTelegram);
    var lecturasAntes = await db.Lecturas.CountAsync();

    await Telegram(TelegramMessage(telegramUserId, "🧑‍🌾 Mi trabajo"));
    var nonce = await Boton(telegramUserId, "orden:" + ordenTelegramId);
    await Telegram(TelegramCallback(telegramUserId, nonce + "|orden:" + ordenTelegramId));
    nonce = await Boton(telegramUserId, "inicio:" + ordenTelegramId);
    await Telegram(TelegramCallback(telegramUserId, nonce + "|inicio:" + ordenTelegramId));
    nonce = await Boton(telegramUserId, "fin:" + ordenTelegramId);
    await Telegram(TelegramCallback(telegramUserId, nonce + "|fin:" + ordenTelegramId));
    await Telegram(TelegramMessage(telegramUserId, "Repare la manguera y verifique el caudal"));
    await StopServer(); await StartServer(telegramSimulado: true);
    Assert((await db.TelegramConversaciones.AsNoTracking().FirstAsync(s => s.Id == telegramUserId)).Estado == "ResultadoTrabajo", "Reinicio durante conversacion conserva borrador y paso actual");
    nonce = await Boton(telegramUserId, "resultado:si");
    await Telegram(TelegramCallback(telegramUserId, nonce + "|resultado:si"));
    nonce = await Boton(telegramUserId, "materiales:si");
    await Telegram(TelegramCallback(telegramUserId, nonce + "|materiales:si"));
    nonce = await Boton(telegramUserId, "producto:" + insumoId);
    await Telegram(TelegramCallback(telegramUserId, nonce + "|producto:" + insumoId));
    await Telegram(TelegramMessage(telegramUserId, "2"));
    nonce = await Boton(telegramUserId, "resumenTrabajo");
    await Telegram(TelegramCallback(telegramUserId, nonce + "|resumenTrabajo"));
    nonce = await Boton(telegramUserId, "guardarTrabajo");
    await Telegram(TelegramCallback(telegramUserId, nonce + "|guardarTrabajo"));

    Assert((await Call("GET", "/api/ordenes", token)).AsArray().First(o => Id(o!) == ordenTelegramId)!["estado"]!.GetValue<string>() == "Completada",
        "La orden se cierra desde el bot y queda visible en la web");
    var stockDespues = (await Call("GET", "/api/insumos", admin)).AsArray().First(i => Id(i!) == insumoId)!["stockActual"]!.GetValue<double>();
    Assert(Math.Abs(stockDespues - (stockAntes - 2)) < 0.001, $"El material se descuenta una sola vez ({unidad})");
    await Telegram(TelegramCallback(telegramUserId, nonce + "|guardarTrabajo"));
    var stockTrasRepetir = (await Call("GET", "/api/insumos", admin)).AsArray().First(i => Id(i!) == insumoId)!["stockActual"]!.GetValue<double>();
    Assert(Math.Abs(stockTrasRepetir - stockDespues) < 0.001, "Pulsar dos veces el guardar no descuenta el material dos veces");
    Assert(await db.Lecturas.CountAsync() == lecturasAntes, "Cerrar labores reales no inventa lecturas de humedad o bateria");

    // Problema con foto, ubicacion verificada, propuesta, autorizacion y verificacion.
    var trabajoTelegramId = (await db.TrabajosCampo.AsNoTracking().OrderByDescending(w => w.Id).FirstAsync(w => w.OrdenId == ordenTelegramId)).Id;
    await Telegram(TelegramMessage(telegramUserId, "⚠️ Avisar un problema"));
    nonce = await Boton(telegramUserId, "cat:");
    await Telegram(TelegramCallback(telegramUserId, nonce + "|cat:Fuga"));
    await Telegram(TelegramMessage(telegramUserId, "Se rompio una manguera del riego"));
    nonce = await Boton(telegramUserId, "prioridad:");
    await Telegram(TelegramCallback(telegramUserId, nonce + "|prioridad:Normal"));
    // La parcela nueva no tiene lotes: el bot pasa directamente a pedir la foto.
    await Telegram(TelegramPhoto(telegramUserId, "foto-simulada"));
    nonce = await Boton(telegramUserId, "seguirFoto");
    await Telegram(TelegramCallback(telegramUserId, nonce + "|seguirFoto"));
    await Telegram(TelegramLocation(telegramUserId, -21.5912, -64.6857));
    nonce = await Boton(telegramUserId, "guardarProblema");
    await Telegram(TelegramCallback(telegramUserId, nonce + "|guardarProblema"));
    var incidencia = await db.IncidenciasCampo.AsNoTracking().OrderByDescending(i => i.Id).FirstAsync(i => i.OperarioId == workerId);
    Assert(incidencia.Categoria == "Fuga" && incidencia.Latitud == -21.5912 && incidencia.Longitud == -64.6857
        && !incidencia.UbicacionVerificada, "El aviso conserva la ubicacion compartida sin presentarla como verificada");
    for (var i = 0; i < 25 && await db.AdjuntosCampo.AsNoTracking().AnyAsync(a => a.IncidenciaId == incidencia.Id && a.Estado == "Pendiente"); i++)
        await Task.Delay(200);
    Assert(await db.AdjuntosCampo.AsNoTracking().AnyAsync(a => a.IncidenciaId == incidencia.Id && a.Estado == "Disponible" && a.Mime == "image/png"),
        "La foto simulada se descarga y asocia al aviso sin datos falsos");
    var fotoId = (await db.AdjuntosCampo.AsNoTracking().FirstAsync(a => a.IncidenciaId == incidencia.Id)).Id;
    await Call("GET", $"/api/campo/adjuntos/{fotoId}", tokenB, expected:403);
    using(var photoRequest = new HttpRequestMessage(HttpMethod.Get,$"/api/campo/adjuntos/{fotoId}")) {
        photoRequest.Headers.Authorization = new("Bearer",token);
        using var response = await http.SendAsync(photoRequest);
        Assert(response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType == "image/png", "Foto disponible solo para parcela autorizada");
    }
    await Telegram(TelegramCallback(telegramUserId, nonce + "|guardarProblema"));
    Assert(await db.IncidenciasCampo.CountAsync(i => i.OperarioId == workerId) == 1,"Repetir boton de reporte no duplica incidencia");

    nonce = await Boton(telegramUserId, "proponer:" + incidencia.Id);
    await Telegram(TelegramCallback(telegramUserId, nonce + "|proponer:" + incidencia.Id));
    await Telegram(TelegramMessage(telegramUserId, "Cambiar la manguera y revisar la valvula"));
    nonce = await Boton(telegramUserId, "guardarPropuesta");
    await Telegram(TelegramCallback(telegramUserId, nonce + "|guardarPropuesta"));
    var propuesta = await db.PropuestasCampo.AsNoTracking().OrderByDescending(p => p.Id).FirstAsync(p => p.IncidenciaId == incidencia.Id);
    Assert(propuesta.Estado == "Pendiente", "La propuesta no equivale a autorizacion ni a trabajo ejecutado");
    await Call("POST", $"/api/campo/propuestas/{propuesta.Id}/autorizar", admin, new { operarioId = workerId, actividad = "Reparar fuga" });
    await Call("POST", $"/api/campo/trabajos/{trabajoTelegramId}/verificar", admin, new { resultado = "Riego revisado", conforme = true });
    var acciones = await db.CampoAuditoria.AsNoTracking().Select(a => a.Accion).ToListAsync();
    foreach (var accion in new[] { "ProblemaReportado", "SolucionPropuesta", "SolucionAutorizada", "ResultadoVerificado" })
        Assert(acciones.Contains(accion), $"La bitacora diferencia la etapa {accion}");
    var trabajoVerificado = await db.TrabajosCampo.AsNoTracking().FirstAsync(w => w.Id == trabajoTelegramId);
    Assert(trabajoVerificado.Verificacion == "Conforme" && trabajoVerificado.VerificadorId.HasValue && trabajoVerificado.VerificadaUtc.HasValue,
        "La verificacion queda ligada al trabajo ejecutado");

    var estadoNotificaciones = await Call("GET", "/api/campo/admin/notificaciones", admin);
    Assert(Count(estadoNotificaciones) > 0, "La cola persistente permite diagnosticar envios sin exponer secretos");
    await Call("POST", $"/api/campo/admin/operarios/{workerId}/prueba", admin, expected: 202);

    // Nuevas funciones Santa Ana: esta suite se ejecuta exclusivamente en la BD de validacion.
    var soporte = await Login("soporte@vitisense.bo");
    var contexto = await Call("GET", "/api/santa-ana/contexto", token);
    Assert(contexto["finca"]!["codigo"]!.GetValue<string>() == "FIN-STA-ANA", "Santa Ana se identifica por codigo, no por FincaId fijo");
    await Call("POST", "/api/santa-ana/cargos", body: new { nombre = "Cargo sin identidad" }, expected: 401);
    await Call("POST", "/api/santa-ana/cargos", token, new { nombre = "Cargo prohibido" }, 403);
    var cargoNuevo = await Call("POST", "/api/santa-ana/cargos", soporte, new { nombre = "  Inspector   de validacion  ", descripcion = "Cargo laboral" });
    await Call("POST", "/api/santa-ana/cargos", admin, new { nombre = "inspector de VALIDACION" }, 409);
    await Call("PUT", $"/api/santa-ana/cargos/{Id(cargoNuevo)}/estado", soporte, new { activo = false });
    Assert(!(await Call("GET", "/api/santa-ana/cargos", token)).AsArray().Any(c => Id(c!) == Id(cargoNuevo)), "Cargo desactivado conserva historia y sale del selector activo");
    Assert((await Call("GET", "/api/auth/perfil", token))["rol"]!.GetValue<string>() == "OperarioCampo", "Los cargos no conceden roles de seguridad");
    await Call("PUT", $"/api/campo/admin/operarios/{workerId}/telefono", soporte, new { telefono = "+59176345678" });
    await Call("PUT", $"/api/campo/admin/operarios/{Id(workerB)}/telefono", admin, new { telefono = "+59176345678" }, 409);
    await Call("PUT", "/api/auth/perfil", token, new { telefono = "+59170000001", rol = "AdminEnologoBodega" }, 405);
    var puntoBody = new { parcelaId, nombre = "Deposito de pruebas", tipo = "Nivel", unidad = "m", bajo = 1, critico = 0.5, vigenciaMin = 60, capacidadLitros = 10000, areaM2 = 2, metodoVolumen = "SeccionConstante" };
    await Call("POST", "/api/santa-ana/agua/puntos", token, puntoBody, 403);
    var puntoAgua = await Call("POST", "/api/santa-ana/agua/puntos", soporte, puntoBody);
    var puntoAguaId = Id(puntoAgua);
    var aguaSinDatos = (await Call("GET", "/api/santa-ana/agua", token)).AsArray().First(p => Id(p!) == puntoAguaId)!;
    Assert(aguaSinDatos["valor"] == null && aguaSinDatos["estado"]!.GetValue<string>() == "Sin datos", "Agua ausente no se convierte en cero");
    var lecturaKey = Guid.NewGuid();
    var lecturaBody = new { idempotencia = lecturaKey, valor = 0, unidad = "m", fechaUtc = DateTime.UtcNow.AddSeconds(-1), metodo = "Regla graduada con seccion constante documentada" };
    await Call("POST", $"/api/santa-ana/agua/puntos/{puntoAguaId}/lecturas", soporte, lecturaBody);
    await Call("POST", $"/api/santa-ana/agua/puntos/{puntoAguaId}/lecturas", soporte, lecturaBody);
    var aguaCero = (await Call("GET", "/api/santa-ana/agua", token)).AsArray().First(p => Id(p!) == puntoAguaId)!;
    Assert(aguaCero["valor"]!.GetValue<decimal>() == 0 && aguaCero["estado"]!.GetValue<string>() == "Critico" && aguaCero["origen"]!.GetValue<string>() == "Manual", "Cero medido permanece cero critico y manual");
    Assert(await db.AguaLecturas.CountAsync(r => r.PuntoId == puntoAguaId) == 1, "Reintentar lectura manual no duplica historial");
    await Call("POST", $"/api/santa-ana/agua/puntos/{puntoAguaId}/lecturas", soporte, new { idempotencia = Guid.NewGuid(), valor = 2, unidad = "L", fechaUtc = DateTime.UtcNow, metodo = "Incorrecto" },400);
    await Call("POST", $"/api/santa-ana/agua/puntos/{puntoAguaId}/lecturas", soporte, new { idempotencia = Guid.NewGuid(), valor = -1, unidad = "m", fechaUtc = DateTime.UtcNow, metodo = "Incorrecto" },400);
    await Call("POST", $"/api/santa-ana/agua/puntos/{puntoAguaId}/lecturas", soporte, new { idempotencia = Guid.NewGuid(), valor = 2, unidad = "m", fechaUtc = DateTime.UtcNow.AddSeconds(-1), metodo = "Calibrado" });
    var aguaVolumen = (await Call("GET", "/api/santa-ana/agua", token)).AsArray().First(p => Id(p!) == puntoAguaId)!;
    Assert(aguaVolumen["volumenLitros"]!.GetValue<decimal>() == 4000, "Volumen solo con metodo valido: 2 m por 2 m2 por 1000 = 4000 L");
    Assert(!(await Call("GET", "/api/santa-ana/agua", tokenB)).AsArray().Any(p => Id(p!) == puntoAguaId), "Operario de otra parcela no consulta el deposito ajeno");
    Assert(VitiSense.Api.SantaAna.SantaAnaService.Volumen(new() { Tipo = "Nivel", Unidad = "m" }, 2) == null, "Altura sin geometria no se convierte en litros");
    Assert(VitiSense.Api.SantaAna.SantaAnaService.Estado(0, DateTime.UtcNow.AddDays(-1), new() { VigenciaMin = 60 },DateTime.UtcNow) == "Desactualizado", "Lectura vencida nunca se presenta como normal");
    await Call("POST", $"/api/santa-ana/agua/puntos/{puntoAguaId}/lecturas", soporte, new { idempotencia = Guid.NewGuid(), valor = 1, unidad = "m", fechaUtc = DateTime.UtcNow.AddSeconds(-1), metodo = "Demostracion explicita", demo = true });
    Assert((await db.AguaLecturas.AsNoTracking().Where(r=>r.PuntoId==puntoAguaId).OrderByDescending(r=>r.Id).FirstAsync()).Origen == "Simulada","Modo demostracion nunca se registra como origen Real");
    var nodoConfig = new VitiSense.Api.Models.NodoCampo { FincaId=1,ParcelaId=parcelaId,CodigoNodo="CHECK-HUMEDAD",NivelCascada=1 };
    db.Nodos.Add(nodoConfig);await db.SaveChangesAsync();
    db.Lecturas.Add(new() {NodoId=nodoConfig.Id,HumedadSueloPct=44,Origen="Desconocida",FechaHoraUtc=DateTime.UtcNow.AddMinutes(-5)});await db.SaveChangesAsync();
    await Call("POST","/api/santa-ana/agua/puntos",soporte,new {parcelaId,nodoId=nodoConfig.Id,nombre="Config humedad",tipo="Humedad",unidad="%",vigenciaMin=1,bajo=40,critico=20});
    var humedadVista = (await Call("GET","/api/santa-ana/agua",token)).AsArray().First(p=>Id(p!) == -nodoConfig.Id)!;
    Assert(humedadVista["estado"]!.GetValue<string>() == "Desactualizado","Vigencia configurable tambien se aplica a telemetria ESP32 compatible");

    var loteCalidad = await Call("POST", "/api/lotes", admin, new { parcelaId, codigoLote = "CALIDAD-VALIDACION", gradosBrixActuales = 20, rendimientoEstimadoKg = 100, estadoFenologico = "Envero" },201);
    var loteCalidadId = Id(loteCalidad);
    await Call("POST", $"/api/santa-ana/calidad/lotes/{loteCalidadId}/produccion", admin, new { cantidadKg = 10, evidencia = "Pesaje de validacion" });
    var destinoBody = new { codigo = "MESA-A", destino = "Mesa", variedad = "Malbec", campania = "2026", cantidadKg = 6 };
    var destinoMesa = await Call("POST", $"/api/santa-ana/calidad/lotes/{loteCalidadId}/destinos", admin, destinoBody);
    await Call("POST", $"/api/santa-ana/calidad/lotes/{loteCalidadId}/destinos", admin, new { codigo = "VINO-B", destino = "Vino", variedad = "Malbec", campania = "2026", cantidadKg = 5 },409);
    var reglas = new[] { new VitiSense.Api.SantaAna.ReglaCalidad("Sanidad", "condicion", "Inspeccion", null,null,"Sano",24,24,true,"Control interno de validacion; OIV II.1.1; no norma universal") };
    var perfilMesa = await Call("POST", "/api/santa-ana/calidad/perfiles", soporte, new { destino = "Mesa", variedad = "Malbec", campania = "2026", reglas });
    var perfilMesaId = Id(perfilMesa); var destinoMesaId = Id(destinoMesa);
    var pendiente = await Call("POST", $"/api/santa-ana/calidad/destinos/{destinoMesaId}/evaluar/{perfilMesaId}",admin);
    Assert(pendiente["resultado"]!.GetValue<string>() == "Pendiente", "Sin reglas aprobadas ni controles nunca hay conformidad");
    await Call("POST", $"/api/santa-ana/calidad/perfiles/{perfilMesaId}/aprobar", soporte, expected:403);
    await Call("POST", $"/api/santa-ana/calidad/perfiles/{perfilMesaId}/aprobar", admin);
    var critical = new { parametro = "Sanidad", texto = "Podrido", unidad = "condicion", metodo = "Inspeccion", evidencia = "Informe de validacion", fechaUtc = DateTime.UtcNow.AddSeconds(-1) };
    await Call("POST", $"/api/santa-ana/calidad/destinos/{destinoMesaId}/controles",soporte,critical);
    var bloqueada = await Call("POST", $"/api/santa-ana/calidad/destinos/{destinoMesaId}/evaluar/{perfilMesaId}",admin);
    Assert(bloqueada["resultado"]!.GetValue<string>() == "Bloqueada" && bloqueada["perfilSnapshot"]!.GetValue<string>().Contains("Version"),"Incumplimiento critico bloquea y conserva version del perfil");
    var perfilVino = await Call("POST", "/api/santa-ana/calidad/perfiles", admin, new { destino = "Vino", variedad = "Malbec", campania = "2026", reglas });
    await Call("POST", $"/api/santa-ana/calidad/destinos/{destinoMesaId}/evaluar/{Id(perfilVino)}",admin,expected:400);
    await Call("GET", "/api/santa-ana/calidad",tokenB);
    Assert(!(await Call("GET", "/api/santa-ana/calidad",tokenB))["destinos"]!.AsArray().Any(d => Id(d!) == destinoMesaId), "Los sublotes de calidad respetan la parcela autorizada");
    var perfilSingani = await Call("POST", "/api/santa-ana/calidad/perfiles",admin,new {destino="Singani",variedad="Malbec",campania="2026",reglas});
    Assert(Id(perfilSingani) != perfilMesaId && Id(perfilSingani) != Id(perfilVino),"Mesa, vino y singani mantienen perfiles separados sin rangos universales");
    var todasReglas = VitiSense.Api.SantaAna.SantaAnaService.ParametrosNecesarios("Mesa").Select(p => new VitiSense.Api.SantaAna.ReglaCalidad(p,"condicion","Inspeccion",null,null,"Conforme",24,24,true,"Regla interna de validacion, no certificacion oficial")).ToArray();
    var perfilCompleto = await Call("POST","/api/santa-ana/calidad/perfiles",admin,new {destino="Mesa",variedad="Malbec",campania="2026",reglas=todasReglas});
    await Call("POST",$"/api/santa-ana/calidad/perfiles/{Id(perfilCompleto)}/aprobar",admin);
    foreach(var r in todasReglas) await Call("POST",$"/api/santa-ana/calidad/destinos/{destinoMesaId}/controles",soporte,new {parametro=r.Parametro,texto="Conforme",unidad=r.Unidad,metodo=r.Metodo,evidencia="Informe interno",fechaUtc=DateTime.UtcNow.AddSeconds(-1)});
    var conforme = await Call("POST",$"/api/santa-ana/calidad/destinos/{destinoMesaId}/evaluar/{Id(perfilCompleto)}",admin);
    Assert(conforme["resultado"]!.GetValue<string>() == "Conforme interno","Solo todos los controles vigentes bajo perfil aprobado permiten conformidad interna");
    await Call("POST",$"/api/santa-ana/calidad/destinos/{destinoMesaId}/controles",soporte,new {parametro="Sanidad",texto="Conforme",unidad="otra unidad",metodo="Inspeccion",evidencia="Informe incompatible",fechaUtc=DateTime.UtcNow});
    var sinUnidad = await Call("POST",$"/api/santa-ana/calidad/destinos/{destinoMesaId}/evaluar/{Id(perfilCompleto)}",admin);
    Assert(sinUnidad["resultado"]!.GetValue<string>() == "Pendiente","Unidad incompatible no produce aprobacion");
    await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"ControlesCalidad\" SET \"FechaUtc\" = now() - interval '3 days' WHERE \"DestinoId\"={destinoMesaId}");
    var vencida = await Call("POST",$"/api/santa-ana/calidad/destinos/{destinoMesaId}/evaluar/{Id(perfilCompleto)}",admin);
    Assert(vencida["resultado"]!.GetValue<string>() == "Pendiente","Controles vencidos no se interpretan como conformidad");

    // Inventario exacto, rollback y concurrencia sobre producto exclusivo de pruebas.
    var conector = new VitiSense.Api.Models.InsumoAgricola { Nombre = "Conectores validacion", Unidad = "ud", StockActual = 10, CostoUnitarioBob = 1 };
    db.Insumos.Add(conector); await db.SaveChangesAsync();
    var consumoKey = Guid.NewGuid();
    object Trabajo(Guid key, string qty, string unit = "ud") => new { idempotencia = key, parcelaId, operarioId = workerId, actividad = "Revisar conectores", horas = 1, resultado = "Revisado", materiales = new[] { new {insumoId = conector.Id, cantidad = qty, unidad = unit } } };
    await Call("POST", "/api/campo/trabajos",admin,Trabajo(consumoKey,"2"));
    Assert((await db.Insumos.AsNoTracking().FirstAsync(i => i.Id == conector.Id)).StockActual == 8, "Con 10 conectores consumir 2 deja exactamente 8");
    await Call("POST", "/api/campo/trabajos",admin,Trabajo(consumoKey,"2"));
    Assert((await db.Insumos.AsNoTracking().FirstAsync(i => i.Id == conector.Id)).StockActual == 8, "Repetir confirmacion mantiene 8 conectores");
    var worksBefore = await db.TrabajosCampo.CountAsync();
    await Call("POST", "/api/campo/trabajos",admin,Trabajo(Guid.NewGuid(),"20"),409);
    await Call("POST", "/api/campo/trabajos",admin,Trabajo(Guid.NewGuid(),"-2"),400);
    await Call("POST", "/api/campo/trabajos",admin,Trabajo(Guid.NewGuid(),"2","L"),400);
    Assert(await db.TrabajosCampo.CountAsync() == worksBefore && (await db.Insumos.AsNoTracking().FirstAsync(i => i.Id == conector.Id)).StockActual == 8,"Errores de stock, negativos y unidad no dejan cambios parciales");
    async Task<int> ConsumirConcurrente() { using var req = new HttpRequestMessage(HttpMethod.Post,"/api/campo/trabajos"); req.Headers.Authorization = new("Bearer",admin); req.Content = JsonContent.Create(Trabajo(Guid.NewGuid(),"6")); using var r = await http.SendAsync(req); return (int)r.StatusCode; }
    var concurrent = await Task.WhenAll(ConsumirConcurrente(), ConsumirConcurrente());
    Assert(concurrent.Count(s => s == 200) == 1 && concurrent.Count(s => s == 409) == 1 && (await db.Insumos.AsNoTracking().FirstAsync(i => i.Id == conector.Id)).StockActual == 2,"Consumos concurrentes serializados: sin stock negativo");
    await Telegram(TelegramMessage(telegramUserId,"❌ Cancelar"));
    Assert((await db.Insumos.AsNoTracking().FirstAsync(i => i.Id == conector.Id)).StockActual == 2,"Cancelar en Telegram no modifica existencias");

    // Tres identidades independientes en el mismo bot; no se presupone UsuarioId == OperarioId.
    var workerCId = Id(workerC);
    await Call("PUT", $"/api/campo/admin/operarios/{workerCId}/telefono",admin,new { telefono = "+59170000003" });
    foreach (var peer in new[] { (op: Id(workerB), user: 910003L, phone: "59176543210"), (op:workerCId, user:910004L, phone:"59170000003") }) {
        var inv = await Call("POST", $"/api/campo/admin/operarios/{peer.op}/invitacion",admin);
        await Telegram(TelegramMessage(peer.user,"/start " + inv["enlace"]!.GetValue<string>().Split("?start=",2)[1]));
        await Telegram(TelegramContact(peer.user,peer.phone));
        await Telegram(TelegramMessage(peer.user,"🧑‍🌾 Mi trabajo"));
    }
    Assert(await db.TelegramVinculos.CountAsync(v => v.Activo) == 3,"Tres operarios vinculados al mismo bot sin limite fijo de usuarios");
    var totalUsers = await db.Usuarios.CountAsync(); var totalOps = await db.Operarios.CountAsync();
    await Telegram(TelegramMessage(919999,"/start"));
    Assert(await db.Usuarios.CountAsync() == totalUsers && await db.Operarios.CountAsync() == totalOps,"/start sin invitacion no crea cuentas ni operarios");
    var beforeTamper = await db.TrabajosCampo.CountAsync();
    await Telegram(TelegramCallback(910003, (await Boton(910003,"orden:" + Id(orderB))) + "|orden:" + ordenTelegramId));
    Assert(await db.TrabajosCampo.CountAsync() == beforeTamper,"Manipular tarea ajena desde otro chat no ejecuta trabajos");
    await Call("PUT", $"/api/campo/admin/operarios/{Id(workerB)}/telefono",soporte,new { telefono = "+59170000004" });
    Assert(!await db.TelegramVinculos.AnyAsync(v => v.OperarioId == workerBId && v.Activo),"Cambiar celular revoca la vinculacion anterior");
    Assert((await db.Operarios.IgnoreQueryFilters().AsNoTracking().FirstAsync(o => o.Id == workerId)).Telefono == "+59176345678","Compartir contacto no modifica celular registrado");

    // Persistencia y aplicacion idempotente del esquema: reiniciar el mismo servidor/datos.
    await StopServer();
    await StartServer();
    token = await Login(workerBody.email, workerBody.password);
    Assert(await db.TelegramVinculos.CountAsync(v => v.OperarioId == workerId && v.Activo && v.TelegramUserId == telegramUserId) == 1,
        "El vinculo de Telegram sobrevive al reinicio sin volver a compartir el contacto");
    Assert(await db.TelegramSalidas.CountAsync(n => n.OperarioId == workerId) > 0, "La cola de avisos persistidos sobrevive al reinicio");
    Assert(await db.AguaLecturas.AnyAsync(r=>r.PuntoId==puntoAguaId) && await db.EvaluacionesCalidad.AnyAsync(e=>e.DestinoId==destinoMesaId),"Agua y evaluaciones de calidad sobreviven al reinicio");
    Assert(Count(await Call("GET", "/api/parcelas?fincaId=1", admin)) == parcelas.Count + 1, "La nueva parcela sobrevive al reinicio");
    Assert((await Call("GET", "/api/ordenes", token)).AsArray().First(o => Id(o!) == Id(order))!["estado"]!.GetValue<string>() == "Completada", "La orden completada no se reinicializa con la demo");
    var cuenta = (await Call("GET", "/api/operarios", token))[0]!;
    Assert((await Call("GET", "/api/operarios", admin)).AsArray().Single(o => Id(o!) == telefonoFormId)!["telefono"]!.GetValue<string>() == "+59171234568", "Celular del formulario persiste tras reiniciar el backend");
    Assert(cuenta["parcelaId"]!.GetValue<int>() == parcelaId && cuenta["tieneCuenta"]!.GetValue<bool>(), "Cuenta y asignaciones sobreviven al reinicio");
    await Call("PUT", $"/api/operarios/{workerId}", admin, new { nombre = workerBody.nombre, ci = workerBody.ci, cargo = workerBody.cargo, fincaId = 1, parcelaId = primeraId, crearCuenta = true, email = workerBody.email });
    Assert(Id((await Call("GET", "/api/parcelas", token))[0]!) == primeraId, "Reasignacion aplica incluso a un JWT ya emitido");
    await Login(workerBody.email, workerBody.password);

    // Comprobacion visual opcional sobre este mismo esquema aislado, nunca sobre datos reales.
    var browserScript = Environment.GetEnvironmentVariable("VITISENSE_BROWSER_CHECK");
    if (!string.IsNullOrWhiteSpace(browserScript))
    {
        var browserStart = new ProcessStartInfo("node") { UseShellExecute = false };
        browserStart.ArgumentList.Add(browserScript);
        browserStart.Environment["VITISENSE_TEST_URL"] = http.BaseAddress!.ToString();
        using var browser = Process.Start(browserStart)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        try { await browser.WaitForExitAsync(timeout.Token); }
        catch { if (!browser.HasExited) browser.Kill(true); throw; }
        Assert(browser.ExitCode == 0, "Flujos de navegador en el esquema aislado");
    }
    checks += await TelegramResponseChecks.Run();
    checks += await TelegramFaultChecks.Run(sandbox);
    checks += await TelegramRuntimeChecks.Run(sandbox);
    Console.WriteLine($"\n{checks} comprobaciones correctas. Esquema aislado: {schema}.");
}
catch
{
    Console.Error.WriteLine(string.Join('\n', logs.TakeLast(30)));
    throw;
}
finally
{
    await StopServer();
    var dropSchema = $"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE";
    await db.Database.ExecuteSqlRawAsync(dropSchema);
}
