using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Data;
using VitiSense.Api.Models;

namespace VitiSense.Api.Services;

/// <summary>
/// Control interno con sensores reales: un nodo "real" es el que recibe lecturas del enlace en vivo
/// (traen HumedadSueloCrudaPct). Sobre esos nodos el sistema nunca inventa lecturas: un riego queda
/// pendiente de verificacion y se confirma solo si la humedad medida sube despues de ejecutarlo.
/// </summary>
public static class VerificacionRiegoService
{
    public const string Pendiente = "Pendiente";
    public const string Verificado = "Verificado";
    public const string NoVerificado = "NoVerificado";

    /// <summary>Subida minima de humedad de suelo (puntos %) para dar por verificado un riego.</summary>
    public const double SubidaMinimaPct = 3.0;
    /// <summary>Ventana para observar la respuesta del sensor tras el riego.</summary>
    public static readonly TimeSpan Ventana = TimeSpan.FromMinutes(30);

    public static bool EsRiego(string tipoLabor) =>
        tipoLabor.Contains("Riego", StringComparison.OrdinalIgnoreCase) ||
        tipoLabor.Contains("Fertirriego", StringComparison.OrdinalIgnoreCase);

    /// <summary>Nodos operativos con lecturas del enlace en vivo en las ultimas 48 h.</summary>
    public static async Task<HashSet<int>> NodosRealesAsync(VitiSenseDbContext ctx, IEnumerable<int> idsNodos)
    {
        var ids = idsNodos.Distinct().ToArray();
        if (ids.Length == 0) return new HashSet<int>();
        var desde = DateTime.UtcNow.AddHours(-48);
        var reales = await ctx.Lecturas.AsNoTracking()
            .Where(l => ids.Contains(l.NodoId) && l.HumedadSueloCrudaPct != null && l.FechaHoraUtc >= desde
                        && l.Nodo != null && l.Nodo.Estado != "EnMantenimiento" && l.Nodo.Estado != "Reemplazado")
            .Select(l => l.NodoId)
            .Distinct()
            .ToListAsync();
        return reales.ToHashSet();
    }

    /// <summary>Promedio de la ultima humedad de suelo (suavizada) de los nodos indicados.</summary>
    public static async Task<double?> HumedadActualAsync(VitiSenseDbContext ctx, ICollection<int> idsNodos)
    {
        if (idsNodos.Count == 0) return null;
        var valores = new List<double>();
        foreach (var id in idsNodos)
        {
            var ultima = await ctx.Lecturas.AsNoTracking()
                .Where(l => l.NodoId == id)
                .OrderByDescending(l => l.FechaHoraUtc)
                .Select(l => (double?)l.HumedadSueloPct)
                .FirstOrDefaultAsync();
            if (ultima.HasValue) valores.Add(ultima.Value);
        }
        return valores.Count > 0 ? Math.Round(valores.Average(), 2) : null;
    }

    /// <summary>Marca un riego como pendiente de verificacion si su cuartel tiene nodos reales.</summary>
    public static async Task IniciarAsync(VitiSenseDbContext ctx, LaborCampo labor, ICollection<int> idsNodosRealesParcela)
    {
        if (!EsRiego(labor.TipoLabor) || idsNodosRealesParcela.Count == 0) return;
        labor.VerificacionSensor = Pendiente;
        labor.HumedadAntesPct = await HumedadActualAsync(ctx, idsNodosRealesParcela);
    }

    /// <summary>
    /// Inicia la verificacion para una labor ya guardada (flujo TrabajoService): busca los nodos reales
    /// de su cuartel. Idempotente: si la labor ya tiene estado de verificacion no la reinicia.
    /// </summary>
    public static async Task IniciarParaLaborAsync(VitiSenseDbContext ctx, LaborCampo labor)
    {
        if (labor.VerificacionSensor != null || !EsRiego(labor.TipoLabor)) return;
        var idsParcela = await ctx.Nodos.AsNoTracking()
            .Where(n => n.ParcelaId == labor.ParcelaId && n.NivelCascada > 0)
            .Select(n => n.Id)
            .ToListAsync();
        var reales = await NodosRealesAsync(ctx, idsParcela);
        await IniciarAsync(ctx, labor, reales);
        if (labor.VerificacionSensor != null) await ctx.SaveChangesAsync();
    }

    /// <summary>
    /// Evalua riegos pendientes (opcionalmente de un cuartel): verificado si la humedad real subio
    /// al menos SubidaMinimaPct dentro de la ventana; no verificado si la ventana vencio sin subida.
    /// Al verificar, cierra las alertas de estres hidrico de esos nodos. El llamador guarda cambios.
    /// </summary>
    public static async Task<int> EvaluarPendientesAsync(VitiSenseDbContext ctx, int? parcelaId = null)
    {
        var q = ctx.Labores.Where(l => l.VerificacionSensor == Pendiente);
        if (parcelaId.HasValue) q = q.Where(l => l.ParcelaId == parcelaId.Value);
        var pendientes = await q.ToListAsync();
        if (pendientes.Count == 0) return 0;

        var ahora = DateTime.UtcNow;
        int resueltas = 0;
        foreach (var labor in pendientes)
        {
            var idsParcela = await ctx.Nodos.AsNoTracking()
                .Where(n => n.ParcelaId == labor.ParcelaId && n.NivelCascada > 0)
                .Select(n => n.Id)
                .ToListAsync();
            var reales = await NodosRealesAsync(ctx, idsParcela);
            if (reales.Count == 0) continue;

            var fin = labor.FechaUtc + Ventana;
            var maxDespues = await ctx.Lecturas.AsNoTracking()
                .Where(l => reales.Contains(l.NodoId) && l.FechaHoraUtc > labor.FechaUtc && l.FechaHoraUtc <= fin)
                .MaxAsync(l => (double?)l.HumedadSueloPct);

            var antes = labor.HumedadAntesPct;
            if (antes.HasValue && maxDespues.HasValue && maxDespues.Value - antes.Value >= SubidaMinimaPct)
            {
                labor.VerificacionSensor = Verificado;
                labor.HumedadDespuesPct = Math.Round(maxDespues.Value, 2);
                labor.FechaVerificacionUtc = ahora;
                resueltas++;

                var alertas = await ctx.Alertas
                    .Where(a => !a.Atendida && a.TipoAlerta == "EstresHidricoSevero" && reales.Contains(a.NodoOrigenId))
                    .ToListAsync();
                foreach (var a in alertas)
                {
                    a.Atendida = true;
                    a.FechaAtencionUtc = ahora;
                    a.UsuarioAtencionId = labor.UsuarioId;
                }
            }
            else if (ahora >= fin)
            {
                labor.VerificacionSensor = NoVerificado;
                labor.HumedadDespuesPct = maxDespues.HasValue ? Math.Round(maxDespues.Value, 2) : await HumedadActualAsync(ctx, reales);
                labor.FechaVerificacionUtc = ahora;
                resueltas++;
            }
        }
        return resueltas;
    }
}
