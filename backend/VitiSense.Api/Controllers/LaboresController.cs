using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Campo;
using System.Security.Claims;
using VitiSense.Api.Data;
using VitiSense.Api.DTOs;
using VitiSense.Api.Models;
using VitiSense.Api.Services;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class LaboresController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public LaboresController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int? fincaId = null)
    {
        var ocultarCostos = User.IsInRole(RolesUsuario.OperarioCampo);
        var query = _context.Labores
            .Include(l => l.Parcela)
            .Include(l => l.Operario)
            .Include(l => l.Insumo)
            .Include(l => l.Usuario)
            .AsQueryable();

        if (fincaId.HasValue && fincaId.Value > 0)
        {
            query = query.Where(l => l.Parcela != null && l.Parcela.FincaId == fincaId.Value);
        }

        if (await VerificacionRiegoService.EvaluarPendientesAsync(_context) > 0)
            await _context.SaveChangesAsync();

        var labores = await query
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
                CostoTotalBob = ocultarCostos ? 0m : l.CostoTotalBob,
                l.Notas,
                UsuarioRegistro = l.Usuario != null ? l.Usuario.NombreCompleto : null,
                UsuarioRol = l.Usuario != null ? l.Usuario.Rol : null,
                l.VerificacionSensor,
                l.HumedadAntesPct,
                l.HumedadDespuesPct,
                l.FechaVerificacionUtc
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
            .Include(l => l.Usuario)
            .FirstOrDefaultAsync(l => l.Id == id);

        if (labor == null)
        {
            return NotFound(new { mensaje = $"Labor de campo con ID {id} no encontrada." });
        }

        return Ok(new {
            labor.Id, labor.ParcelaId, labor.OperarioId, labor.TipoLabor, labor.FechaUtc,
            labor.Horas, labor.InsumoId, labor.CantidadUsada, labor.Notas,
            CostoTotalBob = User.IsInRole(RolesUsuario.OperarioCampo) ? 0m : labor.CostoTotalBob
        });
    }

    /// <summary>
    /// Registra una labor y sus consumos en una sola transaccion compartida con Telegram.
    /// No genera lecturas ni estados de bateria simulados: las mediciones llegan desde el gateway real.
    /// </summary>
    [HttpPost]
    [Authorize(Roles = $"{RolesUsuario.OperarioCampo},{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> Create([FromBody] LaborCreateDto dto)
    {
        var actor = await HttpContext.RequestServices.GetRequiredService<CampoAccess>().FromPrincipal(User);
        var materials = dto.Materiales ?? [];
        if (materials.Count == 0 && dto.InsumoId is > 0 && dto.CantidadUsada > 0)
            materials.Add(new(dto.InsumoId.Value, dto.CantidadUsada.ToString(System.Globalization.CultureInfo.InvariantCulture), ""));
        foreach (var m in materials.Where(m => string.IsNullOrWhiteSpace(m.Unidad)).ToList())
        {
            var product = await _context.Insumos.FindAsync(m.InsumoId);
            materials[materials.IndexOf(m)] = m with { Unidad = product?.Unidad ?? "" };
        }
        var work = await HttpContext.RequestServices.GetRequiredService<TrabajoService>().Complete(actor, new TrabajoCommand
        {
            Idempotencia = dto.Idempotencia ?? Guid.NewGuid(),
            ParcelaId = dto.ParcelaId,
            OperarioId = dto.OperarioId,
            Actividad = string.IsNullOrWhiteSpace(dto.TipoLabor) ? "Riego por Goteo" : dto.TipoLabor,
            Observaciones = dto.Notas ?? "",
            Horas = dto.Horas > 0 ? dto.Horas : 1.0,
            Materiales = materials
        });
        var labor = await _context.Labores.FirstAsync(l => l.Id == work.LaborId);
        // Control interno: un riego en un cuartel con nodos reales queda pendiente de verificacion con sensor
        await VerificacionRiegoService.IniciarParaLaborAsync(_context, labor);
        var insumo = dto.InsumoId is > 0 ? await _context.Insumos.FindAsync(dto.InsumoId.Value) : null;
        return StatusCode(201, new
        {
            mensaje = "Trabajo guardado. El material se desconto una sola vez. Las mediciones deben llegar desde su fuente real.",
            trabajoId = work.Id,
            laborId = labor.Id,
            parcela = (await _context.Parcelas.FirstAsync(p => p.Id == labor.ParcelaId)).Nombre,
            insumoUtilizado = insumo?.Nombre ?? "Ninguno",
            stockRestante = insumo?.StockActual,
            costoTotalBob = actor.Admin ? labor.CostoTotalBob : 0m
        });
    }
    // Politica de inmutabilidad: no existe borrado fisico de labores de campo completadas (auditoria permanente).
}
