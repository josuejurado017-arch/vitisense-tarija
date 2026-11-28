using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Data;

namespace VitiSense.Api.Campo;
public class NotificationService(VitiSenseDbContext db, CampoAccess access, ITelegramTransport transport)
{
    public async Task Queue(TelegramVinculo binding, string key, string text)
    {
        if (await db.TelegramSalidas.AnyAsync(n => n.Clave == key)) return;
        var item = new TelegramSalida { Clave = key, OperarioId = binding.OperarioId, VinculoId = binding.Id, ChatId = binding.TelegramChatId };
        item.Payload = JsonSerializer.Serialize(new { chat_id = item.ChatId, text, reply_markup = new { inline_keyboard = new[] { new[] { new { text = "✅ Recibi el aviso", callback_data = "ack:" + item.Id.ToString("N") } } } } });
        db.TelegramSalidas.Add(item);
    }
    public async Task Collect()
    {
        // La cola es recuperable: una orden/alerta persistida se vuelve a descubrir tras un reinicio.
        foreach (var link in await db.TelegramVinculos.Where(v => v.Activo).ToListAsync())
        {
            CampoActor actor; try { actor = await access.FromUser(link.UsuarioId); } catch (CampoException) { continue; }
            foreach (var order in await db.OrdenesTrabajo.IgnoreQueryFilters().Where(o => o.OperarioAsignadoId == link.OperarioId && o.Estado != "Completada" && actor.Parcelas.Contains(o.ParcelaId)).OrderByDescending(o => o.Id).Take(100).ToListAsync())
                await Queue(link, $"orden:{order.Id}:{link.Id}", "🧑‍🌾 Tienes un trabajo: " + order.TipoLabor + ". Pulsa Mi trabajo para verlo.");
            var nodes = await db.Nodos.IgnoreQueryFilters().Where(n => n.ParcelaId.HasValue && actor.Parcelas.Contains(n.ParcelaId.Value)).Select(n => n.Id).ToArrayAsync();
            foreach (var alert in await db.Alertas.IgnoreQueryFilters().Where(a => !a.Atendida && a.Origen == "Real" && nodes.Contains(a.NodoOrigenId)).OrderByDescending(a => a.FechaHoraUtc).Take(100).ToListAsync())
                await Queue(link, $"alerta:{alert.Id}:{link.Id}", "⚠️ Aviso del campo: " + alert.TipoAlerta + ". Contacta al encargado y revisa tu parcela. Confirmar recibido no cierra el aviso.");
        }
        await db.SaveChangesAsync();
    }
    public async Task<bool> DispatchOne(CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var item = await db.TelegramSalidas.FromSqlRaw("SELECT * FROM \"TelegramSalidas\" WHERE \"Estado\"='Pendiente' AND \"ProximoUtc\"<=now() ORDER BY \"CreadaUtc\" LIMIT 1 FOR UPDATE SKIP LOCKED").FirstOrDefaultAsync(ct);
        if (item == null) { await tx.CommitAsync(ct); return false; }
        if (item.OperarioId.HasValue)
        {
            // Mismo cerrojo que cambiar telefono/desactivar. No iniciar un envio al chat antiguo despues de revocarlo.
            await access.LockOperario(item.OperarioId.Value);
            var active = await db.TelegramVinculos.AnyAsync(v => v.Id == item.VinculoId && v.Activo && v.TelegramChatId == item.ChatId, ct)
                && await db.Operarios.IgnoreQueryFilters().AnyAsync(o => o.Id == item.OperarioId && o.Activo && o.Usuario != null && o.Usuario.Activo, ct);
            if (!active) { item.Estado = "Cancelada"; await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return true; }
        }
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(8));
            var result = await transport.Call(item.Metodo, JsonNode.Parse(item.Payload)!, timeout.Token);
            item.Estado = "Enviada"; item.EnviadaUtc = DateTime.UtcNow; item.MensajeExternoId = result["message_id"]?.GetValue<long>();
        }
        catch (TelegramDeliveryException ex) { item.Intentos++; item.ProximoUtc = DateTime.UtcNow.AddSeconds(Math.Max(ex.RetrySeconds, Math.Min(3600, Math.Pow(2, Math.Min(item.Intentos, 10))))); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { item.Intentos++; item.ProximoUtc = DateTime.UtcNow.AddSeconds(30); }
        catch (HttpRequestException) { item.Intentos++; item.ProximoUtc = DateTime.UtcNow.AddSeconds(30); }
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return true;
    }
    public async Task DownloadOne(CancellationToken ct)
    {
        var file = await db.AdjuntosCampo.Where(f => f.Estado == "Pendiente" && f.TelegramFileId != null && f.Intentos < 5).OrderBy(f => f.FechaUtc).FirstOrDefaultAsync(ct);
        if (file == null) return;
        try
        {
            var data = await transport.Download(file.TelegramFileId!, ct); file.Mime = BitacoraService.ValidateFile(data);
            file.Contenido = data; file.Estado = "Disponible";
        }
        catch (CampoException) { file.Estado = "Rechazado"; }
        catch (TelegramDeliveryException) { file.Intentos++; if (file.Intentos >= 5) file.Estado = "ReintentoNecesario"; }
        await db.SaveChangesAsync(ct);
    }
}
