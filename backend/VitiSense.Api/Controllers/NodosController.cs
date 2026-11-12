using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Data;
using VitiSense.Api.Models;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class NodosController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public NodosController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var nodos = await _context.Nodos
            .OrderBy(n => n.NivelCascada)
            .ThenBy(n => n.CodigoNodo)
            .Select(n => new
            {
                n.Id,
                n.CodigoNodo,
                n.Latitud,
                n.Longitud,
                n.PosicionX3D,
                n.PosicionZ3D,
                n.NivelCascada,
                n.NodoPadreId,
                NodoPadreCodigo = n.NodoPadre != null ? n.NodoPadre.CodigoNodo : null,
                n.NodoPadreRespaldoId,
                NodoPadreRespaldoCodigo = n.NodoPadreRespaldo != null ? n.NodoPadreRespaldo.CodigoNodo : null,
                n.TieneSensorHumoMq2,
                n.PorcentajeBateria,
                n.RssiDbm,
                n.CicloDeepSleepMin,
                n.Estado,
                UltimaLectura = n.Lecturas.OrderByDescending(l => l.FechaHoraUtc).FirstOrDefault()
            })
            .ToListAsync();

        return Ok(nodos);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(int id)
    {
        var nodo = await _context.Nodos
            .Where(n => n.Id == id)
            .Select(n => new
            {
                n.Id,
                n.CodigoNodo,
                n.Latitud,
                n.Longitud,
                n.PosicionX3D,
                n.PosicionZ3D,
                n.NivelCascada,
                n.NodoPadreId,
                NodoPadreCodigo = n.NodoPadre != null ? n.NodoPadre.CodigoNodo : null,
                n.NodoPadreRespaldoId,
                NodoPadreRespaldoCodigo = n.NodoPadreRespaldo != null ? n.NodoPadreRespaldo.CodigoNodo : null,
                n.TieneSensorHumoMq2,
                n.PorcentajeBateria,
                n.RssiDbm,
                n.CicloDeepSleepMin,
                n.Estado,
                LecturasRecientes = n.Lecturas.OrderByDescending(l => l.FechaHoraUtc).Take(20).ToList(),
                Alertas = n.Alertas.OrderByDescending(a => a.FechaHoraUtc).Take(10).ToList()
            })
            .FirstOrDefaultAsync();

        if (nodo == null)
        {
            return NotFound(new { mensaje = $"Nodo con ID {id} no encontrado." });
        }

        return Ok(nodo);
    }

    [HttpPut("{id}/estado")]
    public async Task<IActionResult> ActualizarEstado(int id, [FromBody] ActualizarEstadoDto dto)
    {
        var nodo = await _context.Nodos.FindAsync(id);
        if (nodo == null)
        {
            return NotFound(new { mensaje = $"Nodo con ID {id} no encontrado." });
        }

        nodo.Estado = dto.Estado;
        await _context.SaveChangesAsync();

        return Ok(new { mensaje = $"Estado de {nodo.CodigoNodo} actualizado a {nodo.Estado}." });
    }

    [HttpGet("{id}/lecturas")]
    public async Task<IActionResult> GetLecturas(int id, [FromQuery] int limite = 50)
    {
        var lecturas = await _context.Lecturas
            .Where(l => l.NodoId == id)
            .OrderByDescending(l => l.FechaHoraUtc)
            .Take(Math.Clamp(limite, 1, 500))
            .ToListAsync();

        return Ok(lecturas);
    }
}

public class ActualizarEstadoDto
{
    public string Estado { get; set; } = "Activo"; // Activo, DeepSleep, AlertaIncendio, PerdidaSincronia
}
