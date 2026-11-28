using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Campo;
using VitiSense.Api.Data;
using VitiSense.Api.Models;

namespace VitiSense.Api.SantaAna;
public record AguaDato(decimal Valor, DateTime FechaUtc, string Origen);
public record AguaVista(int Id, int ParcelaId, string Parcela, string Nombre, string Tipo, string Unidad,
    decimal? Valor, DateTime? FechaUtc, string Origen, string Estado, decimal? VolumenLitros,
    decimal? CapacidadLitros, AguaDato[] Historial);

public class SantaAnaService(VitiSenseDbContext db, CampoAccess access)
{
    public const string Codigo = "FIN-STA-ANA";
    public static readonly string[] Destinos = ["Mesa", "Vino", "Singani"];
    public static string[] ParametrosNecesarios(string destino) => new[] { "Suelo y nutricion", "Agua, riego y drenaje", "Sanidad", "Insumos", "Cosecha y trazabilidad" }
        .Concat(destino switch { "Mesa" => new[] { "Madurez", "Azucar/acidez", "Apariencia", "Integridad" },
            "Vino" => new[] { "Azucar", "pH", "Acidez", "Objetivo enologico" },
            _ => new[] { "Variedad", "Procedencia", "Madurez" } }).ToArray();
    public async Task<ParcelaVinedo> Parcela(CampoActor actor, int id)
    {
        actor.Demand(id);
        return await db.Parcelas.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == id && p.Finca != null && p.Finca.Codigo == Codigo)
            ?? throw new CampoException("La parcela no pertenece a Santa Ana.", 403);
    }
    public async Task<LoteCosecha> Lote(CampoActor actor, int id)
    {
        var lote = await db.Lotes.IgnoreQueryFilters().FirstOrDefaultAsync(l => l.Id == id) ?? throw new CampoException("Lote no encontrado.", 404);
        await Parcela(actor, lote.ParcelaId); return lote;
    }
    public async Task<DestinoCosecha> Destino(CampoActor actor, int id)
    {
        var destino = await db.DestinosCosecha.FindAsync(id) ?? throw new CampoException("Sublote no encontrado.", 404);
        await Lote(actor, destino.LoteId); return destino;
    }
    public static string Estado(decimal? value, DateTime? fecha, AguaPunto p, DateTime now)
    {
        if (!value.HasValue || !fecha.HasValue) return "Sin datos";
        if (fecha.Value.AddMinutes(p.VigenciaMin) < now) return "Desactualizado";
        if (p.Critico.HasValue && value <= p.Critico) return "Critico";
        if (p.Bajo.HasValue && value <= p.Bajo) return "Bajo";
        return "Normal";
    }
    public static decimal? Volumen(AguaPunto p, decimal? altura) => altura.HasValue && p.Tipo == "Nivel" && p.Unidad == "m"
        && p.MetodoVolumen == "SeccionConstante" && p.AreaM2 > 0 ? altura * p.AreaM2 * 1000 : null;

    public async Task<AguaVista[]> Agua(CampoActor actor, int dias = 7)
    {
        if (dias is < 1 or > 366) throw new CampoException("Elige entre 1 y 366 dias.");
        var parcels = await db.Parcelas.IgnoreQueryFilters().Where(p => p.Finca != null && p.Finca.Codigo == Codigo && (actor.Admin || actor.Parcelas.Contains(p.Id))).ToListAsync();
        var ids = parcels.Select(p => p.Id).ToArray(); var since = DateTime.UtcNow.AddDays(-dias);
        var points = await db.AguaPuntos.Where(p => ids.Contains(p.ParcelaId)).OrderBy(p => p.Id).ToListAsync();
        var result = new List<AguaVista>();
        foreach (var p in points)
        {
            if (p.NodoId.HasValue) continue; // Configura el nodo sin inventar una segunda fuente de datos.
            var current = await db.AguaLecturas.Where(r => r.PuntoId == p.Id).OrderByDescending(r => r.FechaUtc).ThenByDescending(r => r.Id).FirstOrDefaultAsync();
            var history = await db.AguaLecturas.Where(r => r.PuntoId == p.Id && r.FechaUtc >= since).OrderByDescending(r => r.FechaUtc).Take(2000).Select(r => new AguaDato(r.Valor, r.FechaUtc, r.Origen)).ToArrayAsync();
            result.Add(new(p.Id, p.ParcelaId, parcels.First(x => x.Id == p.ParcelaId).Nombre, p.Nombre, p.Tipo, p.Unidad,
                current?.Valor, current?.FechaUtc, current?.Origen ?? "Desconocida", Estado(current?.Valor, current?.FechaUtc, p, DateTime.UtcNow), Volumen(p, current?.Valor), p.CapacidadLitros, history));
        }
        // Reutilizar humedad compatible sin alterar la trama ESP32 ni interpretar LluviaMm (mm vs mm/h).
        var nodes = await db.Nodos.IgnoreQueryFilters().Where(n => n.ParcelaId.HasValue && ids.Contains(n.ParcelaId.Value) && n.NivelCascada > 0).OrderBy(n => n.Id).ToListAsync();
        foreach (var n in nodes)
        {
            var readings = await db.Lecturas.IgnoreQueryFilters().Where(r => r.NodoId == n.Id && r.FechaHoraUtc >= since).OrderByDescending(r => r.FechaHoraUtc).Take(2000).ToListAsync();
            var latest = await db.Lecturas.IgnoreQueryFilters().Where(r => r.NodoId == n.Id).OrderByDescending(r => r.FechaHoraUtc).FirstOrDefaultAsync();
            var parcel = parcels.First(p => p.Id == n.ParcelaId);
            var config = points.FirstOrDefault(p => p.NodoId == n.Id) ?? new AguaPunto { VigenciaMin = 120, Bajo = (decimal)parcel.UmbralHumedadMinPct };
            var value = latest == null ? (decimal?)null : (decimal)latest.HumedadSueloPct;
            result.Add(new(-n.Id, parcel.Id, parcel.Nombre, n.CodigoNodo, "Humedad", "%", value, latest?.FechaHoraUtc,
                latest?.Origen ?? "Desconocida", Estado(value, latest?.FechaHoraUtc, config, DateTime.UtcNow), null, null,
                readings.Select(r => new AguaDato((decimal)r.HumedadSueloPct, r.FechaHoraUtc, r.Origen)).ToArray()));
        }
        return result.ToArray();
    }
    public async Task<EvaluacionCalidad> Evaluar(CampoActor actor, int destinoId, int perfilId)
    {
        actor.DemandAdmin(); var d = await Destino(actor, destinoId);
        var p = await db.PerfilesCalidad.FindAsync(perfilId) ?? throw new CampoException("Perfil no encontrado.", 404);
        if (d.Destino != p.Destino || d.Variedad != p.Variedad || d.Campania != p.Campania) throw new CampoException("Perfil incompatible con destino, variedad o campaña.");
        var rules = JsonSerializer.Deserialize<ReglaCalidad[]>(p.ReglasJson) ?? [];
        var controls = await db.ControlesCalidad.Where(c => c.DestinoId == d.Id).OrderByDescending(c => c.FechaUtc).ThenByDescending(c => c.Id).ToListAsync();
        var details = rules.Select(r => {
            var c = controls.FirstOrDefault(c => c.Parametro == r.Parametro);
            var pending = c == null || c.FechaUtc.AddHours(r.VigenciaHoras) < DateTime.UtcNow || c.FechaUtc > DateTime.UtcNow
                || c.Unidad != r.Unidad || c.Metodo != r.Metodo || string.IsNullOrWhiteSpace(c.Evidencia);
            var conforms = !pending && (r.Esperado != null ? c!.Texto == r.Esperado : c!.Valor.HasValue && (!r.Min.HasValue || c.Valor >= r.Min) && (!r.Max.HasValue || c.Valor <= r.Max));
            return new { r.Parametro, r.Critico, controlId = c?.Id, estado = pending ? "Pendiente" : conforms ? "Conforme" : "No conforme" };
        }).ToArray();
        var outcome = details.Any(x => x.Critico && x.estado == "No conforme") ? "Bloqueada" :
            p.AprobadorId == null || rules.Length == 0 || ParametrosNecesarios(p.Destino).Except(rules.Select(r => r.Parametro)).Any() || details.Any(x => x.estado == "Pendiente") ? "Pendiente" :
            details.Any(x => x.estado == "No conforme") ? "No conforme" : "Conforme interno";
        var evaluation = new EvaluacionCalidad { DestinoId = d.Id, PerfilId = p.Id, PerfilSnapshot = JsonSerializer.Serialize(p), Resultado = outcome, DetalleJson = JsonSerializer.Serialize(details), UsuarioId = actor.UsuarioId };
        db.EvaluacionesCalidad.Add(evaluation); access.Audit(actor, "CalidadEvaluada", $"Sublote {d.Id}: {outcome}; perfil {p.Id} v{p.Version}");
        await db.SaveChangesAsync(); return evaluation;
    }
}
