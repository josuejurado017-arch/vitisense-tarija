using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Data;
using VitiSense.Api.Models;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class LotesController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public LotesController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var lotes = await _context.Lotes
            .Include(l => l.Parcela)
            .OrderBy(l => l.CodigoLote)
            .Select(l => new
            {
                l.Id,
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
    public async Task<IActionResult> Create([FromBody] LoteCosecha lote)
    {
        if (string.IsNullOrWhiteSpace(lote.CodigoLote))
        {
            return BadRequest(new { mensaje = "El código de lote es obligatorio." });
        }

        var parcelaExiste = await _context.Parcelas.AnyAsync(p => p.Id == lote.ParcelaId);
        if (!parcelaExiste)
        {
            return NotFound(new { mensaje = $"Parcela con ID {lote.ParcelaId} no encontrada." });
        }

        await _context.Lotes.AddAsync(lote);
        await _context.SaveChangesAsync();

        return CreatedAtAction(nameof(GetById), new { id = lote.Id }, lote);
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(int id, [FromBody] LoteCosecha lote)
    {
        var existing = await _context.Lotes.FindAsync(id);
        if (existing == null)
        {
            return NotFound(new { mensaje = $"Lote con ID {id} no encontrado." });
        }

        existing.CodigoLote = lote.CodigoLote;
        existing.GradosBrixActuales = lote.GradosBrixActuales;
        existing.RendimientoEstimadoKg = lote.RendimientoEstimadoKg;
        existing.EstadoFenologico = lote.EstadoFenologico;
        existing.ParcelaId = lote.ParcelaId;

        await _context.SaveChangesAsync();
        return Ok(existing);
    }

    [HttpDelete("{id}")]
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
