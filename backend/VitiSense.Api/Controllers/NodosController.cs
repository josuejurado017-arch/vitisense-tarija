using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Data;
using VitiSense.Api.Models;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class NodosController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public NodosController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int? fincaId = null)
    {
        var query = _context.Nodos.AsQueryable();
        if (fincaId.HasValue && fincaId.Value > 0)
        {
            query = query.Where(n => n.FincaId == fincaId.Value);
        }

        var nodos = await query
            .OrderBy(n => n.NivelCascada)
            .ThenBy(n => n.CodigoNodo)
            .Select(n => new
            {
                n.Id,
                n.FincaId,
                n.ParcelaId,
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

    [HttpPost]
    [Authorize(Roles = RolesUsuario.SoporteIoTVitiSense)]
    public async Task<IActionResult> Create([FromBody] NodoUpsertDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.CodigoNodo))
        {
            return BadRequest(new { mensaje = "CodigoNodo es obligatorio (ej. V-13)." });
        }

        var code = dto.CodigoNodo.Trim().ToUpperInvariant();
        if (await _context.Nodos.AnyAsync(n => n.CodigoNodo.ToUpper() == code))
        {
            return Conflict(new { mensaje = $"Ya existe un nodo registrado con codigo {code}." });
        }

        var nodo = new NodoCampo
        {
            FincaId = dto.FincaId > 0 ? dto.FincaId : 1,
            ParcelaId = dto.ParcelaId,
            CodigoNodo = code,
            Latitud = dto.Latitud != 0 ? dto.Latitud : -21.5830 + (dto.PosicionZ3D * 0.00004),
            Longitud = dto.Longitud != 0 ? dto.Longitud : -64.7890 + (dto.PosicionX3D * 0.00004),
            PosicionX3D = Math.Clamp(dto.PosicionX3D, -110.0, 110.0),
            PosicionZ3D = Math.Clamp(dto.PosicionZ3D, -100.0, 100.0),
            NivelCascada = Math.Clamp(dto.NivelCascada, 0, 4),
            NodoPadreId = dto.NodoPadreId,
            NodoPadreRespaldoId = dto.NodoPadreRespaldoId,
            TieneSensorHumoMq2 = dto.TieneSensorHumoMq2,
            PorcentajeBateria = dto.PorcentajeBateria > 0 ? Math.Clamp(dto.PorcentajeBateria, 0, 100) : 100,
            RssiDbm = dto.RssiDbm != 0 ? dto.RssiDbm : -70,
            CicloDeepSleepMin = dto.CicloDeepSleepMin > 0 ? Math.Clamp(dto.CicloDeepSleepMin, 1, 120) : 20,
            Estado = string.IsNullOrWhiteSpace(dto.Estado) ? "Activo" : dto.Estado
        };

        await _context.Nodos.AddAsync(nodo);
        await _context.SaveChangesAsync();

        // Sembrar primera lectura de inicializacion para que aparezca de inmediato en la malla 3D
        if (nodo.NivelCascada > 0)
        {
            await _context.Lecturas.AddAsync(new LecturaTelemetria
            {
                NodoId = nodo.Id,
                FechaHoraUtc = DateTime.UtcNow,
                TemperaturaSueloC = 20.4,
                HumedadSueloPct = 42.0,
                TemperaturaAmbienteC = 23.5,
                HumedadAmbientePct = 44.0,
                GasHumoPpm = nodo.TieneSensorHumoMq2 ? 12.0 : 0.0,
                VoltajeBateria = 4.12,
                FlagsEstado = 0b00000100
            });
            await _context.SaveChangesAsync();
        }

        return CreatedAtAction(nameof(GetById), new { id = nodo.Id }, nodo);
    }

    [HttpPut("{id}")]
    [Authorize(Roles = RolesUsuario.SoporteIoTVitiSense)]
    public async Task<IActionResult> Update(int id, [FromBody] NodoUpsertDto dto)
    {
        var nodo = await _context.Nodos.FindAsync(id);
        if (nodo == null)
        {
            return NotFound(new { mensaje = $"Nodo con ID {id} no encontrado." });
        }

        if (!string.IsNullOrWhiteSpace(dto.CodigoNodo))
        {
            nodo.CodigoNodo = dto.CodigoNodo.Trim().ToUpperInvariant();
        }

        nodo.Latitud = dto.Latitud != 0 ? dto.Latitud : nodo.Latitud;
        nodo.Longitud = dto.Longitud != 0 ? dto.Longitud : nodo.Longitud;
        nodo.PosicionX3D = Math.Clamp(dto.PosicionX3D, -110.0, 110.0);
        nodo.PosicionZ3D = Math.Clamp(dto.PosicionZ3D, -100.0, 100.0);
        nodo.NivelCascada = Math.Clamp(dto.NivelCascada, 0, 4);
        nodo.NodoPadreId = dto.NodoPadreId == id ? null : dto.NodoPadreId;
        nodo.NodoPadreRespaldoId = dto.NodoPadreRespaldoId == id ? null : dto.NodoPadreRespaldoId;
        nodo.TieneSensorHumoMq2 = dto.TieneSensorHumoMq2;
        // Reasignar cuartel solo si se envia y pertenece a la misma finca del nodo
        if (dto.ParcelaId.HasValue && dto.ParcelaId != nodo.ParcelaId &&
            await _context.Parcelas.AnyAsync(p => p.Id == dto.ParcelaId.Value && p.FincaId == nodo.FincaId))
        {
            nodo.ParcelaId = dto.ParcelaId.Value;
        }
        nodo.CicloDeepSleepMin = dto.CicloDeepSleepMin > 0 ? Math.Clamp(dto.CicloDeepSleepMin, 1, 120) : nodo.CicloDeepSleepMin;
        if (!string.IsNullOrWhiteSpace(dto.Estado))
        {
            nodo.Estado = dto.Estado;
        }

        await _context.SaveChangesAsync();
        return Ok(nodo);
    }

    [HttpPut("{id}/estado")]
    [Authorize(Roles = RolesUsuario.SoporteIoTVitiSense)]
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

    [HttpDelete("{id}")]
    [Authorize(Roles = RolesUsuario.SoporteIoTVitiSense)]
    public async Task<IActionResult> Delete(int id)
    {
        var nodo = await _context.Nodos.FindAsync(id);
        if (nodo == null)
        {
            return NotFound(new { mensaje = $"Nodo con ID {id} no encontrado." });
        }

        if (nodo.NivelCascada == 0)
        {
            return BadRequest(new { mensaje = "No se puede eliminar el Gateway central GW-01 desde el CRUD de nodos." });
        }

        // Desvincular hijos si existieran antes de eliminar
        var hijos = await _context.Nodos.Where(n => n.NodoPadreId == id || n.NodoPadreRespaldoId == id).ToListAsync();
        foreach (var h in hijos)
        {
            if (h.NodoPadreId == id) h.NodoPadreId = nodo.NodoPadreId;
            if (h.NodoPadreRespaldoId == id) h.NodoPadreRespaldoId = null;
        }

        _context.Nodos.Remove(nodo);
        await _context.SaveChangesAsync();

        return Ok(new { mensaje = $"Nodo {nodo.CodigoNodo} eliminado de la topologia." });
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
    public string Estado { get; set; } = "Activo"; // Activo, DeepSleep, AlertaIncendio, PerdidaSincronia, EnMantenimiento, Reemplazado
}

public class NodoUpsertDto
{
    public int FincaId { get; set; } = 1;
    public int? ParcelaId { get; set; }
    public string CodigoNodo { get; set; } = string.Empty;
    public double Latitud { get; set; }
    public double Longitud { get; set; }
    public double PosicionX3D { get; set; }
    public double PosicionZ3D { get; set; }
    public int NivelCascada { get; set; } = 3;
    public int? NodoPadreId { get; set; }
    public int? NodoPadreRespaldoId { get; set; }
    public bool TieneSensorHumoMq2 { get; set; }
    public int PorcentajeBateria { get; set; } = 100;
    public int RssiDbm { get; set; } = -72;
    public int CicloDeepSleepMin { get; set; } = 20;
    public string Estado { get; set; } = "Activo";
}
