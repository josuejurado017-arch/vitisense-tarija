using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Data;
using VitiSense.Api.Models;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class InsumosController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public InsumosController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var ocultarCostos = User.IsInRole(RolesUsuario.OperarioCampo);
        var insumos = await _context.Insumos
            .AsNoTracking()
            .OrderBy(i => i.Categoria)
            .ThenBy(i => i.Nombre)
            .ToListAsync();

        if (ocultarCostos)
        {
            return Ok(insumos.Select(i => new
            {
                i.Id,
                i.Nombre,
                i.Categoria,
                i.StockActual,
                i.Unidad,
                i.StockMinimo,
                CostoUnitarioBob = 0m
            }));
        }

        return Ok(insumos);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(int id)
    {
        var insumo = await _context.Insumos.FindAsync(id);
        if (insumo == null)
        {
            return NotFound(new { mensaje = $"Insumo con ID {id} no encontrado." });
        }
        return Ok(insumo);
    }

    [HttpPost]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> Create([FromBody] InsumoAgricola insumo)
    {
        if (string.IsNullOrWhiteSpace(insumo.Nombre))
        {
            return BadRequest(new { mensaje = "El nombre del insumo es requerido." });
        }

        await _context.Insumos.AddAsync(insumo);
        await _context.SaveChangesAsync();

        return CreatedAtAction(nameof(GetById), new { id = insumo.Id }, insumo);
    }

    [HttpPut("{id}")]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> Update(int id, [FromBody] InsumoAgricola insumo)
    {
        var existing = await _context.Insumos.FindAsync(id);
        if (existing == null)
        {
            return NotFound(new { mensaje = $"Insumo con ID {id} no encontrado." });
        }

        existing.Nombre = insumo.Nombre;
        existing.Categoria = insumo.Categoria;
        existing.StockActual = insumo.StockActual;
        existing.Unidad = insumo.Unidad;
        existing.StockMinimo = insumo.StockMinimo;
        existing.CostoUnitarioBob = insumo.CostoUnitarioBob;

        await _context.SaveChangesAsync();
        return Ok(existing);
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> Delete(int id)
    {
        var insumo = await _context.Insumos.FindAsync(id);
        if (insumo == null)
        {
            return NotFound(new { mensaje = $"Insumo con ID {id} no encontrado." });
        }

        _context.Insumos.Remove(insumo);
        await _context.SaveChangesAsync();

        return Ok(new { mensaje = $"Insumo {insumo.Nombre} eliminado con exito." });
    }
}
