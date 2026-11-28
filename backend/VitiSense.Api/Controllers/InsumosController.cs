using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using VitiSense.Api.Data;
using VitiSense.Api.Models;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class InsumosController : ControllerBase
{
    private readonly VitiSenseDbContext _context;
    private readonly ILogger<InsumosController> _logger;

    public InsumosController(VitiSenseDbContext context, ILogger<InsumosController> logger)
    {
        _context = context;
        _logger = logger;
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
        var insumo = await _context.Insumos.AsNoTracking().FirstOrDefaultAsync(i => i.Id == id);
        if (insumo == null)
        {
            return NotFound(new { mensaje = $"Insumo con ID {id} no encontrado." });
        }

        if (User.IsInRole(RolesUsuario.OperarioCampo))
        {
            return Ok(new
            {
                insumo.Id,
                insumo.Nombre,
                insumo.Categoria,
                insumo.StockActual,
                insumo.Unidad,
                insumo.StockMinimo,
                CostoUnitarioBob = 0m
            });
        }

        return Ok(insumo);
    }

    [HttpPost]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> Create([FromBody] InsumoUpsertDto? dto)
    {
        if (dto == null || string.IsNullOrWhiteSpace(dto.Nombre))
        {
            return BadRequest(new { mensaje = "El nombre del insumo es obligatorio." });
        }

        if (string.IsNullOrWhiteSpace(dto.Unidad))
        {
            return BadRequest(new { mensaje = "La unidad de medida es obligatoria (ej. Kg, L, u)." });
        }

        if (double.IsNaN(dto.StockActual) || double.IsInfinity(dto.StockActual) || dto.StockActual < 0 ||
            double.IsNaN(dto.StockMinimo) || double.IsInfinity(dto.StockMinimo) || dto.StockMinimo < 0 ||
            dto.CostoUnitarioBob < 0)
        {
            return BadRequest(new { mensaje = "El stock inicial, stock minimo y costo unitario deben ser valores numericos mayores o iguales a cero." });
        }

        var entidad = new InsumoAgricola
        {
            Nombre = dto.Nombre.Trim(),
            Categoria = string.IsNullOrWhiteSpace(dto.Categoria) ? "Fertilizante" : dto.Categoria.Trim(),
            StockActual = Math.Round(dto.StockActual, 2),
            Unidad = dto.Unidad.Trim(),
            StockMinimo = Math.Round(dto.StockMinimo, 2),
            CostoUnitarioBob = Math.Round(dto.CostoUnitarioBob, 2)
        };

        try
        {
            await _context.Insumos.AddAsync(entidad);
            await _context.SaveChangesAsync();
            return CreatedAtAction(nameof(GetById), new { id = entidad.Id }, entidad);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException pg && pg.SqlState == "23505")
        {
            // Secuencia de ID desincronizada en PostgreSQL/Supabase: resincronizar y reintentar una vez
            _logger.LogWarning(ex, "Secuencia PK desincronizada en tabla Insumos. Resincronizando secuencia y reintentando insercion.");
            _context.ChangeTracker.Clear();

            await _context.Database.ExecuteSqlRawAsync(
                @"SELECT setval(pg_get_serial_sequence('""Insumos""', 'Id'), COALESCE((SELECT MAX(""Id"") FROM ""Insumos""), 0) + 1, false);");

            entidad.Id = 0;
            await _context.Insumos.AddAsync(entidad);
            await _context.SaveChangesAsync();

            return CreatedAtAction(nameof(GetById), new { id = entidad.Id }, entidad);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error al registrar insumo agricola {Nombre}", dto.Nombre);
            var detalle = ex.InnerException?.Message ?? ex.Message;
            return StatusCode(500, new { mensaje = $"Error en base de datos al registrar el insumo: {detalle}" });
        }
    }

    [HttpPut("{id}")]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> Update(int id, [FromBody] InsumoUpsertDto? dto)
    {
        if (dto == null || string.IsNullOrWhiteSpace(dto.Nombre))
        {
            return BadRequest(new { mensaje = "El nombre del insumo es obligatorio." });
        }

        var existing = await _context.Insumos.FindAsync(id);
        if (existing == null)
        {
            return NotFound(new { mensaje = $"Insumo con ID {id} no encontrado." });
        }

        existing.Nombre = dto.Nombre.Trim();
        existing.Categoria = string.IsNullOrWhiteSpace(dto.Categoria) ? existing.Categoria : dto.Categoria.Trim();
        existing.StockActual = Math.Max(0, Math.Round(dto.StockActual, 2));
        existing.Unidad = string.IsNullOrWhiteSpace(dto.Unidad) ? existing.Unidad : dto.Unidad.Trim();
        existing.StockMinimo = Math.Max(0, Math.Round(dto.StockMinimo, 2));
        existing.CostoUnitarioBob = Math.Max(0m, Math.Round(dto.CostoUnitarioBob, 2));

        await _context.SaveChangesAsync();
        return Ok(existing);
    }

    [HttpPatch("{id}/reponer")]
    [HttpPost("{id}/reponer")]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> ReponerStock(int id, [FromBody] ReponerInsumoDto? dto)
    {
        if (dto == null || double.IsNaN(dto.CantidadAgregada) || double.IsInfinity(dto.CantidadAgregada) || dto.CantidadAgregada <= 0)
        {
            return BadRequest(new { mensaje = "La cantidad agregada debe ser mayor a cero." });
        }

        if (dto.NuevoCostoUnitarioBs.HasValue && dto.NuevoCostoUnitarioBs.Value < 0)
        {
            return BadRequest(new { mensaje = "El nuevo costo unitario en Bs. no puede ser negativo." });
        }

        var existing = await _context.Insumos.FindAsync(id);
        if (existing == null)
        {
            return NotFound(new { mensaje = $"Insumo con ID {id} no encontrado." });
        }

        existing.StockActual = Math.Round(existing.StockActual + dto.CantidadAgregada, 2);
        if (dto.NuevoCostoUnitarioBs.HasValue)
        {
            existing.CostoUnitarioBob = Math.Round(dto.NuevoCostoUnitarioBs.Value, 2);
        }

        await _context.SaveChangesAsync();

        var valorInsumoBob = Math.Round(Convert.ToDecimal(existing.StockActual) * existing.CostoUnitarioBob, 2);
        return Ok(new
        {
            mensaje = $"Se repusieron +{Math.Round(dto.CantidadAgregada, 2)} {existing.Unidad} en {existing.Nombre}. Nuevo stock: {existing.StockActual} {existing.Unidad}.",
            insumo = existing,
            valorInsumoBob
        });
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

public class InsumoUpsertDto
{
    public string Nombre { get; set; } = string.Empty;
    public string Categoria { get; set; } = "Fertilizante";
    public double StockActual { get; set; }
    public string Unidad { get; set; } = "Kg";
    public double StockMinimo { get; set; }
    public decimal CostoUnitarioBob { get; set; }
}

public class ReponerInsumoDto
{
    public double CantidadAgregada { get; set; }
    public decimal? NuevoCostoUnitarioBs { get; set; }
}
