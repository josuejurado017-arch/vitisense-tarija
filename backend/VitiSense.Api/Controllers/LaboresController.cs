using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Data;
using VitiSense.Api.DTOs;
using VitiSense.Api.Models;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class LaboresController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public LaboresController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var labores = await _context.Labores
            .Include(l => l.Parcela)
            .Include(l => l.Operario)
            .Include(l => l.Insumo)
            .OrderByDescending(l => l.FechaUtc)
            .Select(l => new
            {
                l.Id,
                l.ParcelaId,
                ParcelaNombre = l.Parcela != null ? l.Parcela.Nombre : "",
                l.OperarioId,
                OperarioNombre = l.Operario != null ? l.Operario.Nombre : "",
                OperarioCargo = l.Operario != null ? l.Operario.Cargo : "",
                l.TipoLabor,
                l.FechaUtc,
                l.Horas,
                l.InsumoId,
                InsumoNombre = l.Insumo != null ? l.Insumo.Nombre : null,
                InsumoUnidad = l.Insumo != null ? l.Insumo.Unidad : null,
                l.CantidadUsada,
                l.CostoTotalBob,
                l.Notas
            })
            .ToListAsync();

        return Ok(labores);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(int id)
    {
        var labor = await _context.Labores
            .Include(l => l.Parcela)
            .Include(l => l.Operario)
            .Include(l => l.Insumo)
            .FirstOrDefaultAsync(l => l.Id == id);

        if (labor == null)
        {
            return NotFound(new { mensaje = $"Labor de campo con ID {id} no encontrada." });
        }

        return Ok(labor);
    }

    /// <summary>
    /// Registra una labor agronómica descontando automáticamente el stock del insumo utilizado.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] LaborCreateDto dto)
    {
        if (dto.ParcelaId <= 0 || dto.OperarioId <= 0)
        {
            return BadRequest(new { mensaje = "ParcelaId y OperarioId son requeridos." });
        }

        var parcela = await _context.Parcelas.FindAsync(dto.ParcelaId);
        if (parcela == null)
        {
            return NotFound(new { mensaje = $"Parcela con ID {dto.ParcelaId} no encontrada." });
        }

        var operario = await _context.Operarios.FindAsync(dto.OperarioId);
        if (operario == null)
        {
            return NotFound(new { mensaje = $"Operario con ID {dto.OperarioId} no encontrado." });
        }

        decimal costoCalculado = dto.CostoTotalBob ?? 0;
        InsumoAgricola? insumo = null;

        // Descuento automático de stock si se utilizó un insumo
        if (dto.InsumoId.HasValue && dto.InsumoId.Value > 0)
        {
            insumo = await _context.Insumos.FindAsync(dto.InsumoId.Value);
            if (insumo == null)
            {
                return NotFound(new { mensaje = $"Insumo con ID {dto.InsumoId.Value} no encontrado." });
            }

            if (dto.CantidadUsada > 0)
            {
                if (insumo.StockActual < dto.CantidadUsada)
                {
                    return BadRequest(new
                    {
                        mensaje = $"Stock insuficiente para {insumo.Nombre}. Disponible: {insumo.StockActual} {insumo.Unidad}, Solicitado: {dto.CantidadUsada} {insumo.Unidad}."
                    });
                }

                // Descontar inventario
                insumo.StockActual -= dto.CantidadUsada;

                // Calcular costo si no vino explícito
                if (costoCalculado == 0)
                {
                    costoCalculado = Convert.ToDecimal(dto.CantidadUsada) * insumo.CostoUnitarioBob;
                }
            }
        }

        var labor = new LaborCampo
        {
            ParcelaId = dto.ParcelaId,
            OperarioId = dto.OperarioId,
            TipoLabor = string.IsNullOrWhiteSpace(dto.TipoLabor) ? "Riego por Goteo" : dto.TipoLabor,
            FechaUtc = dto.FechaUtc ?? DateTime.UtcNow,
            Horas = dto.Horas > 0 ? dto.Horas : 1.0,
            InsumoId = dto.InsumoId > 0 ? dto.InsumoId : null,
            CantidadUsada = dto.CantidadUsada,
            CostoTotalBob = costoCalculado,
            Notas = dto.Notas
        };

        await _context.Labores.AddAsync(labor);
        await _context.SaveChangesAsync();

        return StatusCode(201, new
        {
            mensaje = "Labor registrada con éxito y stock descontado.",
            laborId = labor.Id,
            parcela = parcela.Nombre,
            operario = operario.Nombre,
            tipoLabor = labor.TipoLabor,
            insumoUtilizado = insumo != null ? insumo.Nombre : "Ninguno",
            stockRestante = insumo != null ? insumo.StockActual : (double?)null,
            costoTotalBob = labor.CostoTotalBob
        });
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(int id)
    {
        var labor = await _context.Labores.FindAsync(id);
        if (labor == null)
        {
            return NotFound(new { mensaje = $"Labor con ID {id} no encontrada." });
        }

        _context.Labores.Remove(labor);
        await _context.SaveChangesAsync();

        return Ok(new { mensaje = $"Labor {id} eliminada con éxito." });
    }
}
