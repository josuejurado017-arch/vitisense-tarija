using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using VitiSense.Api.Data;
using VitiSense.Api.DTOs;
using VitiSense.Api.Models;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class DashboardController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public DashboardController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet("kpis-gerenciales")]
    public async Task<IActionResult> GetKpisGerenciales([FromQuery] int? fincaId = null)
    {
        var nodosQ = _context.Nodos.Where(n => n.NivelCascada > 0);
        var parcelasQ = _context.Parcelas.AsQueryable();
        var lotesQ = _context.Lotes.Include(l => l.Parcela).AsQueryable();
        var alertasQ = _context.Alertas.Include(a => a.NodoOrigen).Where(a => !a.Atendida);
        var laboresQ = _context.Labores.Include(l => l.Parcela).AsQueryable();

        if (fincaId.HasValue && fincaId.Value > 0)
        {
            nodosQ = nodosQ.Where(n => n.FincaId == fincaId.Value);
            parcelasQ = parcelasQ.Where(p => p.FincaId == fincaId.Value);
            lotesQ = lotesQ.Where(l => l.FincaId == fincaId.Value || (l.Parcela != null && l.Parcela.FincaId == fincaId.Value));
            alertasQ = alertasQ.Where(a => a.NodoOrigen != null && a.NodoOrigen.FincaId == fincaId.Value);
            laboresQ = laboresQ.Where(l => l.Parcela != null && l.Parcela.FincaId == fincaId.Value);
        }

        var nodos = await nodosQ.ToListAsync();
        var parcelas = await parcelasQ.ToListAsync();
        var insumos = await _context.Insumos.ToListAsync();
        var lotes = await lotesQ.ToListAsync();
        var alertas = await alertasQ.ToListAsync();
        var labores = await laboresQ.ToListAsync();

        // Promedios de telemetria solo con nodos operativos (excluye mantenimiento / reemplazados)
        var idsNodosFinca = nodos
            .Where(n => n.Estado != "EnMantenimiento" && n.Estado != "Reemplazado")
            .Select(n => n.Id).ToHashSet();

        // Obtener la última lectura de cada nodo de la finca
        var ultimasLecturas = await _context.Lecturas
            .Where(l => idsNodosFinca.Contains(l.NodoId))
            .GroupBy(l => l.NodoId)
            .Select(g => g.OrderByDescending(l => l.FechaHoraUtc).FirstOrDefault()!)
            .ToListAsync();

        var kpis = new DashboardKpisDto
        {
            TotalNodos = nodos.Count,
            NodosActivos = nodos.Count(n => n.Estado == "Activo"),
            NodosDeepSleep = nodos.Count(n => n.Estado == "DeepSleep"),
            NodosAlertaIncendio = nodos.Count(n => n.Estado == "AlertaIncendio"),
            BateriaPromedioPct = nodos.Count > 0 ? Math.Round(nodos.Average(n => n.PorcentajeBateria), 1) : 0,
            RssiPromedioDbm = nodos.Count > 0 ? Math.Round(nodos.Average(n => (double)n.RssiDbm), 1) : 0,

            TemperaturaAmbientePromedioC = ultimasLecturas.Count > 0 ? Math.Round(ultimasLecturas.Average(l => l.TemperaturaAmbienteC), 1) : 0,
            HumedadAmbientePromedioPct = ultimasLecturas.Count > 0 ? Math.Round(ultimasLecturas.Average(l => l.HumedadAmbientePct), 1) : 0,
            TemperaturaSueloPromedioC = ultimasLecturas.Any(l => l.TemperaturaSueloC.HasValue)
                ? Math.Round(ultimasLecturas.Where(l => l.TemperaturaSueloC.HasValue).Average(l => l.TemperaturaSueloC!.Value), 1)
                : 0,
            HumedadSueloPromedioPct = ultimasLecturas.Count > 0 ? Math.Round(ultimasLecturas.Average(l => l.HumedadSueloPct), 1) : 0,

            TotalAlertasActivas = alertas.Count,
            AlertasIncendioActivas = alertas.Count(a => a.TipoAlerta == "IncendioFlooding"),
            AlertasEstresHidricoActivas = alertas.Count(a => a.TipoAlerta == "EstresHidricoSevero"),

            TotalParcelas = parcelas.Count,
            InsumosBajoStockMinimo = insumos.Count(i => i.StockActual <= i.StockMinimo),
            GradosBrixPromedio = lotes.Count > 0 ? Math.Round(lotes.Average(l => l.GradosBrixActuales), 2) : 0,
            CostoTotalLaboresBob = User.IsInRole(RolesUsuario.OperarioCampo) ? 0m : labores.Sum(l => l.CostoTotalBob)
        };

        // Humedad por cuartel basada en lecturas reales de los nodos asignados a cada parcela
        var lecturaPorNodo = ultimasLecturas.ToDictionary(l => l.NodoId);
        var humProm = ultimasLecturas.Count > 0 ? ultimasLecturas.Average(l => l.HumedadSueloPct) : 40.0;
        foreach (var p in parcelas.OrderBy(x => x.Id))
        {
            var nodosCuartel = nodos.Where(n => n.ParcelaId == p.Id).ToList();
            if (nodosCuartel.Count == 0)
            {
                var np = p.Nombre.ToLowerInvariant();
                nodosCuartel = nodos.Where(n =>
                    ((np.Contains("norte") || np.Contains("tolomosa")) && n.PosicionZ3D <= -22) ||
                    ((np.Contains("central") || np.Contains("lazaretto")) && n.PosicionZ3D >= -18 && n.PosicionZ3D <= 32) ||
                    ((np.Contains("quebrada") || np.Contains("perimetral") || np.Contains("uriondo")) && n.PosicionZ3D >= 36)
                ).ToList();
            }

            var lecturasCuartel = nodosCuartel
                .Where(n => lecturaPorNodo.ContainsKey(n.Id))
                .Select(n => lecturaPorNodo[n.Id].HumedadSueloPct)
                .ToList();

            var humParcela = lecturasCuartel.Count > 0
                ? Math.Round(lecturasCuartel.Average(), 1)
                : Math.Round(humProm, 1);

            kpis.HumedadPorParcela.Add(new ParcelaHumedadKpi
            {
                ParcelaId = p.Id,
                Nombre = p.Nombre,
                VariedadUva = p.VariedadUva,
                HumedadActualPromedioPct = humParcela,
                UmbralMinimoPct = p.UmbralHumedadMinPct,
                EnRiesgoEstres = humParcela < p.UmbralHumedadMinPct
            });
        }

        return Ok(kpis);
    }

    [HttpGet("alertas-recientes")]
    public async Task<IActionResult> GetAlertasRecientes([FromQuery] bool soloActivas = true, [FromQuery] int? fincaId = null)
    {
        var query = _context.Alertas
            .Include(a => a.NodoOrigen)
            .Include(a => a.UsuarioAtencion)
            .AsQueryable();

        if (soloActivas)
        {
            query = query.Where(a => !a.Atendida);
        }

        if (fincaId.HasValue && fincaId.Value > 0)
        {
            query = query.Where(a => a.NodoOrigen != null && a.NodoOrigen.FincaId == fincaId.Value);
        }

        var alertas = await query
            .OrderByDescending(a => a.FechaHoraUtc)
            .Take(30)
            .Select(a => new
            {
                a.Id,
                NodoCodigo = a.NodoOrigen != null ? a.NodoOrigen.CodigoNodo : "",
                a.FechaHoraUtc,
                a.TipoAlerta,
                a.ValorDetectado,
                a.MensajeIdUnico,
                a.Atendida,
                a.FechaAtencionUtc,
                AtendidaPor = a.UsuarioAtencion != null ? a.UsuarioAtencion.NombreCompleto : null
            })
            .ToListAsync();

        return Ok(alertas);
    }

    [HttpPut("alertas/{id}/atender")]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> AtenderAlerta(int id)
    {
        var alerta = await _context.Alertas.Include(a => a.NodoOrigen).FirstOrDefaultAsync(a => a.Id == id);
        if (alerta == null)
        {
            return NotFound(new { mensaje = $"Alerta con ID {id} no encontrada." });
        }

        alerta.Atendida = true;
        alerta.FechaAtencionUtc = DateTime.UtcNow;

        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!string.IsNullOrEmpty(userIdClaim) && int.TryParse(userIdClaim, out var userId))
        {
            alerta.UsuarioAtencionId = userId;
        }

        if (alerta.NodoOrigen != null && alerta.NodoOrigen.Estado == "AlertaIncendio")
        {
            alerta.NodoOrigen.Estado = "Activo";
        }

        await _context.SaveChangesAsync();

        return Ok(new { mensaje = $"Alerta {id} marcada como atendida y nodo normalizado a Activo." });
    }
}
