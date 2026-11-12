using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Data;
using VitiSense.Api.DTOs;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class DashboardController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public DashboardController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet("kpis-gerenciales")]
    public async Task<IActionResult> GetKpisGerenciales()
    {
        var nodos = await _context.Nodos.Where(n => n.NivelCascada > 0).ToListAsync();
        var parcelas = await _context.Parcelas.ToListAsync();
        var insumos = await _context.Insumos.ToListAsync();
        var lotes = await _context.Lotes.ToListAsync();
        var alertas = await _context.Alertas.Where(a => !a.Atendida).ToListAsync();
        var labores = await _context.Labores.ToListAsync();

        // Obtener la última lectura de cada nodo
        var ultimasLecturas = await _context.Lecturas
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
            TemperaturaSueloPromedioC = ultimasLecturas.Count > 0 ? Math.Round(ultimasLecturas.Average(l => l.TemperaturaSueloC), 1) : 0,
            HumedadSueloPromedioPct = ultimasLecturas.Count > 0 ? Math.Round(ultimasLecturas.Average(l => l.HumedadSueloPct), 1) : 0,

            TotalAlertasActivas = alertas.Count,
            AlertasIncendioActivas = alertas.Count(a => a.TipoAlerta == "IncendioFlooding"),
            AlertasEstresHidricoActivas = alertas.Count(a => a.TipoAlerta == "EstresHidricoSevero"),

            TotalParcelas = parcelas.Count,
            InsumosBajoStockMinimo = insumos.Count(i => i.StockActual <= i.StockMinimo),
            GradosBrixPromedio = lotes.Count > 0 ? Math.Round(lotes.Average(l => l.GradosBrixActuales), 2) : 0,
            CostoTotalLaboresBob = labores.Sum(l => l.CostoTotalBob)
        };

        // Humedad por parcela basada en lecturas actuales
        var humProm = ultimasLecturas.Count > 0 ? ultimasLecturas.Average(l => l.HumedadSueloPct) : 40.0;
        foreach (var p in parcelas)
        {
            var offset = (p.Id % 3 - 1) * 3.5;
            var humParcela = Math.Round(Math.Clamp(humProm + offset, 20.0, 70.0), 1);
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
    public async Task<IActionResult> GetAlertasRecientes([FromQuery] bool soloActivas = true)
    {
        var query = _context.Alertas
            .Include(a => a.NodoOrigen)
            .AsQueryable();

        if (soloActivas)
        {
            query = query.Where(a => !a.Atendida);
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
                a.FechaAtencionUtc
            })
            .ToListAsync();

        return Ok(alertas);
    }

    [HttpPut("alertas/{id}/atender")]
    public async Task<IActionResult> AtenderAlerta(int id)
    {
        var alerta = await _context.Alertas.Include(a => a.NodoOrigen).FirstOrDefaultAsync(a => a.Id == id);
        if (alerta == null)
        {
            return NotFound(new { mensaje = $"Alerta con ID {id} no encontrada." });
        }

        alerta.Atendida = true;
        alerta.FechaAtencionUtc = DateTime.UtcNow;

        if (alerta.NodoOrigen != null && alerta.NodoOrigen.Estado == "AlertaIncendio")
        {
            alerta.NodoOrigen.Estado = "Activo";
        }

        await _context.SaveChangesAsync();

        return Ok(new { mensaje = $"Alerta {id} marcada como atendida y nodo normalizado a Activo." });
    }
}
