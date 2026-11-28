using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Data;
using VitiSense.Api.Models;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class LotesController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public LotesController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int? fincaId = null)
    {
        var query = _context.Lotes
            .Include(l => l.Parcela)
            .AsQueryable();

        if (fincaId.HasValue && fincaId.Value > 0)
        {
            query = query.Where(l => l.FincaId == fincaId.Value || (l.Parcela != null && l.Parcela.FincaId == fincaId.Value));
        }

        var lotes = await query
            .OrderBy(l => l.CodigoLote)
            .Select(l => new
            {
                l.Id,
                l.FincaId,
                l.ParcelaId,
                ParcelaNombre = l.Parcela != null ? l.Parcela.Nombre : "",
                VariedadUva = l.Parcela != null ? l.Parcela.VariedadUva : "",
                l.CodigoLote,
                l.GradosBrixActuales,
                l.RendimientoEstimadoKg,
                l.EstadoFenologico
            })
            .ToListAsync();

        return Ok(lotes);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(int id)
    {
        var lote = await _context.Lotes
            .Include(l => l.Parcela)
            .FirstOrDefaultAsync(l => l.Id == id);

        if (lote == null)
        {
            return NotFound(new { mensaje = $"Lote con ID {id} no encontrado." });
        }

        return Ok(lote);
    }

    [HttpPost]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> Create([FromBody] LoteCosecha lote)
    {
        if (string.IsNullOrWhiteSpace(lote.CodigoLote))
        {
            return BadRequest(new { mensaje = "El código de lote es obligatorio." });
        }

        var codigo = lote.CodigoLote.Trim().ToUpperInvariant();
        if (await _context.Lotes.AnyAsync(x => x.CodigoLote.ToUpper() == codigo))
        {
            return Conflict(new { mensaje = $"Ya existe un lote registrado con el código {codigo}." });
        }

        var parcela = await _context.Parcelas.FindAsync(lote.ParcelaId);
        if (parcela == null)
        {
            return NotFound(new { mensaje = $"Parcela con ID {lote.ParcelaId} no encontrada." });
        }

        lote.FincaId = parcela.FincaId;
        lote.CodigoLote = codigo;
        lote.GradosBrixActuales = Math.Round(Math.Clamp(lote.GradosBrixActuales, 0.0, 40.0), 1);
        lote.RendimientoEstimadoKg = Math.Max(0.0, lote.RendimientoEstimadoKg);
        lote.EstadoFenologico = string.IsNullOrWhiteSpace(lote.EstadoFenologico) ? "Envero" : lote.EstadoFenologico.Trim();
        lote.Parcela = null;

        await _context.Lotes.AddAsync(lote);
        await _context.SaveChangesAsync();

        return CreatedAtAction(nameof(GetById), new { id = lote.Id }, lote);
    }

    [HttpPut("{id}")]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> Update(int id, [FromBody] LoteCosecha lote)
    {
        var existing = await _context.Lotes.FindAsync(id);
        if (existing == null)
        {
            return NotFound(new { mensaje = $"Lote con ID {id} no encontrado." });
        }

        if (!string.IsNullOrWhiteSpace(lote.CodigoLote))
        {
            existing.CodigoLote = lote.CodigoLote.Trim().ToUpperInvariant();
        }
        existing.GradosBrixActuales = Math.Round(Math.Clamp(lote.GradosBrixActuales, 0.0, 40.0), 1);
        existing.RendimientoEstimadoKg = Math.Max(0.0, lote.RendimientoEstimadoKg);
        existing.EstadoFenologico = string.IsNullOrWhiteSpace(lote.EstadoFenologico) ? existing.EstadoFenologico : lote.EstadoFenologico.Trim();
        if (lote.ParcelaId > 0)
        {
            var parcelaExiste = await _context.Parcelas.AnyAsync(p => p.Id == lote.ParcelaId);
            if (!parcelaExiste)
            {
                return NotFound(new { mensaje = $"Parcela con ID {lote.ParcelaId} no encontrada." });
            }
            existing.ParcelaId = lote.ParcelaId;
        }

        await _context.SaveChangesAsync();
        return Ok(existing);
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> Delete(int id)
    {
        var lote = await _context.Lotes.FindAsync(id);
        if (lote == null)
        {
            return NotFound(new { mensaje = $"Lote con ID {id} no encontrado." });
        }

        _context.Lotes.Remove(lote);
        await _context.SaveChangesAsync();

        return Ok(new { mensaje = $"Lote {lote.CodigoLote} eliminado." });
    }
}
