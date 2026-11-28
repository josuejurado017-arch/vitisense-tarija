using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitiSense.Api.Data;

namespace VitiSense.Api.Campo;

public enum TelegramActivationResult { Activated, InvitationMissing, ForeignContact, AccountInactive, InvitationInvalid, PhoneMismatch, AlreadyLinked }

public class LinkService(VitiSenseDbContext db, CampoAccess access, IOptions<TelegramOptions> options)
{
    public async Task Revoke(int operarioId)
    {
        var now = DateTime.UtcNow;
        var links = await db.TelegramVinculos.Where(v => v.OperarioId == operarioId && v.Activo).ToListAsync();
        foreach (var v in links) { v.Activo = false; v.RevocadoUtc = now; }
        foreach (var i in await db.TelegramInvitaciones.Where(i => i.OperarioId == operarioId && !i.Revocada && i.UsadaUtc == null).ToListAsync()) i.Revocada = true;
        foreach (var n in await db.TelegramSalidas.Where(n => n.OperarioId == operarioId && n.Estado == "Pendiente").ToListAsync()) n.Estado = "Cancelada";
        // Las conversaciones vinculadas se vuelven inutilizables; el handler revalida identidad en cada mensaje.
    }
    public async Task SetPhone(CampoActor actor, int id, string phone)
    {
        actor.DemandAdmin();
        var normalized = CampoValidation.NormalizePhone(phone);
        await using var tx = db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync() : null;
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"telefono:" + normalized},0))");
        await access.LockOperario(id);
        if (await db.Operarios.IgnoreQueryFilters().AnyAsync(o => o.Id != id && o.Telefono == normalized))
            throw new CampoException("Ese celular ya pertenece a otro operario.", 409);
        var op = await db.Operarios.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id) ?? throw new CampoException("Operario no encontrado.", 404);
        if (op.Telefono != normalized)
        {
            var previous = op.Telefono;
            await Revoke(id);
            op.Telefono = normalized; op.TelefonoActualizadoPor = actor.UsuarioId; op.TelefonoActualizadoUtc = DateTime.UtcNow;
            access.Audit(actor, "TelefonoCambiado", System.Text.Json.JsonSerializer.Serialize(new { anterior = previous, nuevo = normalized }), id);
            await db.SaveChangesAsync();
        }
        if (tx != null) await tx.CommitAsync();
    }
    public async Task<object> Invite(CampoActor actor, int id)
    {
        actor.DemandAdmin();
        if (!System.Text.RegularExpressions.Regex.IsMatch(options.Value.BotUsername, @"^[A-Za-z0-9_]{5,32}bot$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            throw new CampoException("Configura el nombre del bot en el servidor antes de generar enlaces.", 409);
        await using var tx = await db.Database.BeginTransactionAsync();
        await access.LockOperario(id);
        var op = await db.Operarios.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == id && o.Activo) ?? throw new CampoException("El operario no esta activo.", 409);
        if (op.UsuarioId == null || string.IsNullOrWhiteSpace(op.Telefono)) throw new CampoException("Registra su cuenta y celular primero.");
        await Revoke(id);
        var raw = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var invite = new TelegramInvitacion { OperarioId = id, CreadorId = actor.UsuarioId, TokenHash = CampoValidation.Hash(raw), TelefonoHash = CampoValidation.Hash(op.Telefono), VenceUtc = DateTime.UtcNow.AddMinutes(Math.Clamp(options.Value.InvitationMinutes, 5, 1440)) };
        db.TelegramInvitaciones.Add(invite);
        access.Audit(actor, "InvitacionCreada", invite.Id.ToString(), id);
        await db.SaveChangesAsync(); await tx.CommitAsync();
        // El token se devuelve una sola vez al panel autorizado; en BD solo existe su hash.
        return new { enlace = $"https://t.me/{options.Value.BotUsername}?start={raw}", venceUtc = invite.VenceUtc };
    }
    public async Task<TelegramActivationResult> Activate(TelegramConversacion session, long fromId, long contactUserId, string phone)
    {
        var invite = session.InvitacionId.HasValue ? await db.TelegramInvitaciones.FindAsync(session.InvitacionId.Value) : null;
        if (invite == null) return TelegramActivationResult.InvitationMissing;
        await access.LockOperario(invite.OperarioId);
        var op = await db.Operarios.IgnoreQueryFilters().Include(o => o.Usuario).FirstAsync(o => o.Id == invite.OperarioId);
        string? normalized = null;
        try { normalized = CampoValidation.NormalizePhone(phone.StartsWith('+') ? phone : "+" + phone); } catch (CampoException) { }
        var failure = fromId != contactUserId || session.ChatId != fromId ? TelegramActivationResult.ForeignContact
            : !op.Activo || op.UsuarioId == null || op.Usuario?.Activo != true ? TelegramActivationResult.AccountInactive
            : invite.Revocada || invite.UsadaUtc != null || invite.VenceUtc <= DateTime.UtcNow ? TelegramActivationResult.InvitationInvalid
            : normalized == null || normalized != op.Telefono || invite.TelefonoHash != CampoValidation.Hash(op.Telefono ?? "") ? TelegramActivationResult.PhoneMismatch
            : TelegramActivationResult.Activated;
        if (failure != TelegramActivationResult.Activated || op.UsuarioId == null)
        {
            access.Audit(null, "VinculacionRechazada", failure.ToString(), op.Id, fromId);
            return failure;
        }
        if (await db.TelegramVinculos.AnyAsync(v => v.Activo && (v.TelegramUserId == fromId || v.OperarioId == op.Id))) {
            access.Audit(null, "VinculacionRechazada", nameof(TelegramActivationResult.AlreadyLinked), op.Id, fromId);
            return TelegramActivationResult.AlreadyLinked;
        }
        // Esta operacion se ejecuta dentro de la transaccion/cerrojo del handler, junto con la respuesta.
        var consumed = await db.TelegramInvitaciones.Where(i => i.Id == invite.Id && !i.Revocada && i.UsadaUtc == null && i.VenceUtc > DateTime.UtcNow)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.UsadaUtc, DateTime.UtcNow));
        if (consumed != 1) return TelegramActivationResult.InvitationInvalid;
        db.TelegramVinculos.Add(new TelegramVinculo { OperarioId = op.Id, UsuarioId = op.UsuarioId.Value, TelegramUserId = fromId, TelegramChatId = session.ChatId });
        session.InvitacionId = null; session.Estado = "Menu"; session.Datos = "{}";
        access.Audit(new(op.UsuarioId.Value, op.Id, false, []), "TelegramVinculado", "Contacto propio validado", op.Id, fromId);
        return TelegramActivationResult.Activated;
    }
}
