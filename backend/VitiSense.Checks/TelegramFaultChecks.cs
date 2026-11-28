using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VitiSense.Api.Campo;
using VitiSense.Api.Data;
using VitiSense.Api.SantaAna;

public static class TelegramFaultChecks
{
    public static async Task<int> Run(string connection)
    {
        int count = 0;
        void Check(bool condition, string text) { if (!condition) throw new Exception(text); count++; Console.WriteLine($"CHAT FAULT {count}: {text}"); }
        var options = new DbContextOptionsBuilder<VitiSenseDbContext>().UseNpgsql(connection).Options;
        await using var db = new VitiSenseDbContext(options,new CampoScope());
        var oldPending = await db.TelegramSalidas.Where(n => n.Estado == "Pendiente").ToListAsync();
        foreach(var n in oldPending) n.ProximoUtc = DateTime.UtcNow.AddHours(1);
        var item = new TelegramSalida { ChatId = 999000, Payload = "{\"chat_id\":999000,\"text\":\"Prueba ficticia\"}" };
        db.TelegramSalidas.Add(item); await db.SaveChangesAsync();
        var transport = new TelegramSimuladoTransport(); var access = new CampoAccess(db); var queue = new NotificationService(db,access,transport);
        foreach(var failure in new Exception[] { new HttpRequestException("Red simulada"), new TelegramDeliveryException(120),new TelegramDeliveryException(30),new TaskCanceledException("Timeout simulado") }) {
            transport.Fallos.Enqueue(failure); var before = item.Intentos;
            await queue.DispatchOne();
            Check(item.Estado == "Pendiente" && item.EnviadaUtc == null && item.Intentos == before+1 && item.ProximoUtc > DateTime.UtcNow,"Error de red/429/servidor/timeout conserva aviso pendiente y reintento");
            if (failure is TelegramDeliveryException { RetrySeconds:120 }) Check(item.ProximoUtc > DateTime.UtcNow.AddSeconds(110),"Limite 429 respeta retry_after");
            item.ProximoUtc = DateTime.UtcNow.AddSeconds(-1); await db.SaveChangesAsync();
        }
        await queue.DispatchOne(); Check(item.Estado == "Enviada" && item.EnviadaUtc != null,"Solo tras envio exitoso se marca enviada");
        var binding = await db.TelegramVinculos.FirstAsync(v => v.Activo);
        var notice = new TelegramSalida { OperarioId=binding.OperarioId,VinculoId=binding.Id,ChatId=binding.TelegramChatId,Estado="Enviada",EnviadaUtc=DateTime.UtcNow };
        db.TelegramSalidas.Add(notice); await db.SaveChangesAsync();
        var beforeOrders = await db.OrdenesTrabajo.Select(o=>new {o.Id,o.Estado}).OrderBy(o=>o.Id).ToListAsync();
        var beforeIncidents = await db.IncidenciasCampo.Select(i=>new {i.Id,i.Estado}).OrderBy(i=>i.Id).ToListAsync();
        var config = Options.Create(new TelegramOptions { Token="falso",BotUsername="vitisense_pruebas_bot", Mode="Polling",Simulado=true });
        var handler = new TelegramUpdateHandler(db,access,new LinkService(db,access,config),new TrabajoService(db,access),new BitacoraService(db,access),config,new SantaAnaService(db,access));
        var update = new JsonObject { ["update_id"]=9900001L,["callback_query"]=new JsonObject { ["id"]="ack-simulado",["from"]=new JsonObject {["id"]=binding.TelegramUserId},["data"]="ack:"+notice.Id.ToString("N"),["message"]=new JsonObject {["chat"]=new JsonObject {["id"]=binding.TelegramChatId,["type"]="private"}} } };
        await handler.Handle(update); await handler.Handle(update);
        Check(notice.RecibidaUtc != null,"Confirmacion de recepcion idempotente persistida");
        Check(beforeOrders.SequenceEqual(await db.OrdenesTrabajo.Select(o=>new {o.Id,o.Estado}).OrderBy(o=>o.Id).ToListAsync()) && beforeIncidents.SequenceEqual(await db.IncidenciasCampo.Select(i=>new {i.Id,i.Estado}).OrderBy(i=>i.Id).ToListAsync()),"Confirmar recibido no completa tareas ni cierra incidencias");
        var services = new ServiceCollection(); services.AddLogging(); services.AddSingleton<IOptions<TelegramOptions>>(config);
        var observedTransport = new PollingObserver(transport);
        services.AddSingleton<ITelegramTransport>(observedTransport); services.AddScoped<CampoScope>();
        services.AddDbContext<VitiSenseDbContext>(o=>o.UseNpgsql(connection));
        services.AddScoped<CampoAccess>();services.AddScoped<LinkService>();services.AddScoped<TrabajoService>();services.AddScoped<BitacoraService>();services.AddScoped<SantaAnaService>();services.AddScoped<TelegramUpdateHandler>();services.AddScoped<NotificationService>();
        services.AddSingleton<TelegramWorker>();
        services.AddSingleton<TelegramRuntime>();
        await using var provider = services.BuildServiceProvider();
        transport.Entradas.Enqueue(new JsonObject {["update_id"]=9900002L,["message"]=new JsonObject {["from"]=new JsonObject {["id"]=binding.TelegramUserId},["chat"]=new JsonObject {["id"]=binding.TelegramChatId,["type"]="private"},["text"]="/menu"}});
        db.TelegramSalidas.Add(new TelegramSalida { ChatId = 999000, Payload = "{\"chat_id\":999000,\"text\":\"Pendiente simulado\"}" });
        await db.SaveChangesAsync();
        var worker = provider.GetRequiredService<TelegramWorker>(); await worker.StartAsync(CancellationToken.None);
        try {
            for(int i=0;i<60 && !await db.TelegramUpdates.AnyAsync(u=>u.Id==9900002);i++) await Task.Delay(100);
            Check(await db.TelegramUpdates.AnyAsync(u=>u.Id==9900002),"Polling simulado procesa actualizacion sin webhook ni red externa");
            Check(await db.TelegramCursores.AnyAsync(c=>c.Id=="vitisense_pruebas_bot" && c.Offset==9900003),"Polling persiste offset tras el commit del update");
            Check(observedTransport.Timeouts.TryPeek(out var timeout) && timeout == 0,"La cola pendiente evita otros 20 segundos de bloqueo entre respuestas");
        } finally {await worker.StopAsync(CancellationToken.None);worker.Dispose();}
        return count;
    }
    private sealed class PollingObserver(ITelegramTransport inner) : ITelegramTransport
    {
        public System.Collections.Concurrent.ConcurrentQueue<int> Timeouts { get; } = new();
        public Task<JsonNode> Call(string method, JsonNode payload, CancellationToken ct = default)
        {
            if (method == "getUpdates") Timeouts.Enqueue(payload["timeout"]!.GetValue<int>());
            return inner.Call(method, payload, ct);
        }
        public Task<byte[]> Download(string fileId, CancellationToken ct = default) => inner.Download(fileId, ct);
    }
}
