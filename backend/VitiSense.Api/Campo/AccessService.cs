using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Data;
using VitiSense.Api.Models;

namespace VitiSense.Api.Campo;

public sealed record CampoActor(int UsuarioId, int? OperarioId, bool Admin, int[] Parcelas)
{
    public bool Can(int parcelaId) => Admin || Parcelas.Contains(parcelaId);
    public void Demand(int parcelaId) { if (!Can(parcelaId)) throw new CampoException("No tienes permiso para esa parcela.", 403); }
    public void DemandAdmin() { if (!Admin) throw new CampoException("Esta accion requiere al encargado.", 403); }
}

// Nunca autorregistro: 401 sin identidad y 403 sin rol autorizado.
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class ManageCampoAttribute : Attribute, IAsyncAuthorizationFilter
{
    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var u = context.HttpContext.User;
        if (!(u.Identity?.IsAuthenticated == true && (u.IsInRole(RolesUsuario.AdminEnologoBodega) || u.IsInRole(RolesUsuario.SoporteIoTVitiSense))))
            context.Result = new ObjectResult(new { mensaje = "Solo administrador y soporte pueden administrar operarios y celulares." }) { StatusCode = u.Identity?.IsAuthenticated == true ? 403 : 401 };
        return Task.CompletedTask;
    }
}

public class CampoAccess(VitiSenseDbContext db)
{
    public Task<CampoActor> FromPrincipal(ClaimsPrincipal user) => int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
        ? FromUser(id) : throw new CampoException("Debes iniciar sesion.", 403);

    public async Task<CampoActor> FromUser(int id)
    {
        var user = await db.Usuarios.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.Activo)
            ?? throw new CampoException("La cuenta esta desactivada. Habla con el encargado.", 403);
        if (user.Rol is RolesUsuario.AdminEnologoBodega or RolesUsuario.SoporteIoTVitiSense) return new(id, null, true, []);
        var op = await db.Operarios.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(o => o.UsuarioId == id && o.Activo)
            ?? throw new CampoException("Tu acceso no esta activo. Habla con el encargado.", 403);
        if (!op.FincaId.HasValue) throw new CampoException("El encargado debe asignarte una finca.", 403);
        var ids = await db.OperarioParcelas.Where(x => x.OperarioId == op.Id).Select(x => x.ParcelaId).ToArrayAsync();
        var parcels = await db.Parcelas.IgnoreQueryFilters().Where(p => p.FincaId == op.FincaId &&
            (ids.Length > 0 ? ids.Contains(p.Id) : p.Id == op.ParcelaId))
            .Select(p => p.Id).ToArrayAsync();
        return new(id, op.Id, false, parcels);
    }

    public void Audit(CampoActor? actor, string action, string detail, int? operarioId = null, long? telegramId = null) =>
        db.CampoAuditoria.Add(new CampoAudit { UsuarioId = actor?.UsuarioId, OperarioId = operarioId ?? actor?.OperarioId, TelegramUserId = telegramId, Accion = action, Detalle = detail });

    public async Task LockOperario(int id) => await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Operarios\" WHERE \"Id\"={id} FOR UPDATE");
}
