using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Data;
using VitiSense.Api.Models;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ParcelasController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public ParcelasController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int? fincaId = null)
    {
        var query = _context.Parcelas.AsNoTracking().AsQueryable();
        if (fincaId.HasValue && fincaId.Value > 0)
        {
            query = query.Where(p => p.FincaId == fincaId.Value);
        }

        var parcelas = await query
            .OrderBy(p => p.Id)
            .ToListAsync();

        return Ok(parcelas);
    }

    [HttpPut("{id}/umbral")]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> ActualizarUmbral(int id, [FromBody] ActualizarUmbralDto dto)
    {
        var parcela = await _context.Parcelas.FindAsync(id);
        if (parcela == null)
        {
            return NotFound(new { mensaje = $"Parcela con ID {id} no encontrada." });
        }

        parcela.UmbralHumedadMinPct = Math.Clamp(dto.UmbralHumedadMinPct, 10.0, 90.0);
        await _context.SaveChangesAsync();

        return Ok(new
        {
            mensaje = $"Umbral de humedad de {parcela.Nombre} actualizado a {parcela.UmbralHumedadMinPct}%.",
            parcelaId = parcela.Id,
            umbralHumedadMinPct = parcela.UmbralHumedadMinPct
        });
    }
}

public class ActualizarUmbralDto
{
    public double UmbralHumedadMinPct { get; set; }
}

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class OperariosController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public OperariosController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var operarios = await _context.Operarios
            .AsNoTracking()
            .OrderBy(o => o.Nombre)
            .ToListAsync();

        return Ok(operarios);
    }

    [HttpPost]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> Create([FromBody] OperarioUpsertDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Nombre) || string.IsNullOrWhiteSpace(dto.Ci) || string.IsNullOrWhiteSpace(dto.Cargo))
        {
            return BadRequest(new { mensaje = "Nombre, CI y cargo del operario son obligatorios." });
        }

        var ciNorm = dto.Ci.Trim().ToUpperInvariant();
        if (await _context.Operarios.AnyAsync(o => o.Ci.ToUpper() == ciNorm))
        {
            return Conflict(new { mensaje = $"Ya existe un operario registrado con CI {ciNorm}." });
        }

        var nuevo = new Operario
        {
            Nombre = dto.Nombre.Trim(),
            Ci = ciNorm,
            Cargo = dto.Cargo.Trim()
        };

        await _context.Operarios.AddAsync(nuevo);
        await _context.SaveChangesAsync();

        return CreatedAtAction(nameof(GetAll), new { id = nuevo.Id }, nuevo);
    }

    [HttpPut("{id}")]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> Update(int id, [FromBody] OperarioUpsertDto dto)
    {
        var existing = await _context.Operarios.FindAsync(id);
        if (existing == null)
        {
            return NotFound(new { mensaje = $"Operario con ID {id} no encontrado." });
        }

        if (string.IsNullOrWhiteSpace(dto.Nombre) || string.IsNullOrWhiteSpace(dto.Ci) || string.IsNullOrWhiteSpace(dto.Cargo))
        {
            return BadRequest(new { mensaje = "Nombre, CI y cargo del operario son obligatorios." });
        }

        existing.Nombre = dto.Nombre.Trim();
        existing.Ci = dto.Ci.Trim().ToUpperInvariant();
        existing.Cargo = dto.Cargo.Trim();

        await _context.SaveChangesAsync();
        return Ok(existing);
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> Delete(int id)
    {
        var existing = await _context.Operarios.FindAsync(id);
        if (existing == null)
        {
            return NotFound(new { mensaje = $"Operario con ID {id} no encontrado." });
        }

        var tieneLabores = await _context.Labores.AnyAsync(l => l.OperarioId == id);
        if (tieneLabores)
        {
            return Conflict(new { mensaje = $"No se puede eliminar a {existing.Nombre} porque tiene labores registradas en bitácora auditada." });
        }

        _context.Operarios.Remove(existing);
        await _context.SaveChangesAsync();
        return Ok(new { mensaje = $"Operario {existing.Nombre} eliminado." });
    }
}

public class OperarioUpsertDto
{
    public string Nombre { get; set; } = string.Empty;
    public string Ci { get; set; } = string.Empty;
    public string Cargo { get; set; } = string.Empty;
}
