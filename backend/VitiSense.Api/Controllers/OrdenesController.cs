using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using VitiSense.Api.Data;
using VitiSense.Api.Models;
using VitiSense.Api.Services;
using VitiSense.Api.Campo;
using System.Security.Cryptography;
using System.Text;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class OrdenesController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public OrdenesController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int? fincaId = null)
    {
        var query = _context.OrdenesTrabajo
            .Include(o => o.Parcela)
            .Include(o => o.OperarioAsignado)
            .Include(o => o.InsumoSugerido)
            .Include(o => o.UsuarioCompletado)
            .AsQueryable();

        if (fincaId.HasValue && fincaId.Value > 0)
        {
            query = query.Where(o => o.Parcela != null && o.Parcela.FincaId == fincaId.Value);
        }

        var ordenes = await query
            .OrderBy(o => o.Estado == "Completada" ? 1 : 0)
            .ThenByDescending(o => o.Prioridad == "Urgente" ? 3 : o.Prioridad == "Alta" ? 2 : 1)
            .ThenByDescending(o => o.FechaCreacionUtc)
            .Select(o => new
            {
                o.Id,
                o.CodigoOrden,
                o.ParcelaId,
                ParcelaNombre = o.Parcela != null ? o.Parcela.Nombre : "",
                VariedadUva = o.Parcela != null ? o.Parcela.VariedadUva : "",
                o.OperarioAsignadoId,
                OperarioNombre = o.OperarioAsignado != null ? o.OperarioAsignado.Nombre : "Sin asignar",
                o.TipoLabor,
                o.DescripcionTarea,
                o.HorasEstimadas,
                o.VolumenAguaM3,
                o.InsumoSugeridoId,
                InsumoNombre = o.InsumoSugerido != null ? o.InsumoSugerido.Nombre : null,
                InsumoUnidad = o.InsumoSugerido != null ? o.InsumoSugerido.Unidad : null,
                InsumoStockActual = o.InsumoSugerido != null ? o.InsumoSugerido.StockActual : (double?)null,
                o.CantidadSugerida,
                o.Prioridad,
                o.Estado,
                o.Origen,
                o.FirmaAutorizacion,
                o.FechaCreacionUtc,
                o.FechaCompletadaUtc,
                CompletadoPor = o.UsuarioCompletado != null ? o.UsuarioCompletado.NombreCompleto : null
            })
            .ToListAsync();

        return Ok(ordenes);
    }

    [HttpPost]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> Create([FromBody] CrearOrdenDto dto)
    {
        var parcela = await _context.Parcelas.FindAsync(dto.ParcelaId);
        if (parcela == null)
        {
            return NotFound(new { mensaje = $"Parcela {dto.ParcelaId} no encontrada." });
        }

        if (dto.OperarioAsignadoId.HasValue)
        {
            var operario = await _context.Operarios.FindAsync(dto.OperarioAsignadoId.Value);
            if (operario == null || (operario.FincaId.HasValue && operario.FincaId != parcela.FincaId)
                || (operario.ParcelaId.HasValue && operario.ParcelaId != parcela.Id))
                return BadRequest(new { mensaje = "El operario no esta disponible para esa finca o parcela." });
        }

        var count = await _context.OrdenesTrabajo.CountAsync();
        var firma = User.FindFirst("matricula")?.Value ?? User.FindFirst(ClaimTypes.Name)?.Value ?? "ADMIN";

        var orden = new OrdenTrabajo
        {
            CodigoOrden = $"OT-{DateTime.UtcNow:yyyy}-{100 + count + 1}",
            ParcelaId = dto.ParcelaId,
            OperarioAsignadoId = dto.OperarioAsignadoId,
            TipoLabor = string.IsNullOrWhiteSpace(dto.TipoLabor) ? "Riego por Goteo" : dto.TipoLabor,
            DescripcionTarea = dto.DescripcionTarea,
            HorasEstimadas = dto.HorasEstimadas > 0 ? dto.HorasEstimadas : 2.0,
            VolumenAguaM3 = dto.VolumenAguaM3,
            InsumoSugeridoId = dto.InsumoSugeridoId,
            CantidadSugerida = dto.CantidadSugerida,
            Prioridad = string.IsNullOrWhiteSpace(dto.Prioridad) ? "Normal" : dto.Prioridad,
            Estado = "Pendiente",
            Origen = "Manual",
            FirmaAutorizacion = firma,
            FechaCreacionUtc = DateTime.UtcNow
        };

        await _context.OrdenesTrabajo.AddAsync(orden);
        await _context.SaveChangesAsync();

        return StatusCode(201, orden);
    }

    /// <summary>
    /// Cierre rapido en 2 toques desde celular del Operario:
    /// Crea la LaborCampo, descuenta inventario automaticamente y actualiza los sensores de la parcela.
    /// </summary>
    [HttpPost("{id}/completar")]
    [Authorize(Roles = $"{RolesUsuario.OperarioCampo},{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> CompletarOrden(int id, [FromBody] CompletarOrdenDto? dto)
    {
        var orden = await _context.OrdenesTrabajo.Include(o => o.InsumoSugerido).FirstOrDefaultAsync(o => o.Id == id);
        if (orden == null) return NotFound(new { mensaje = "Trabajo no encontrado." });
        var access = HttpContext.RequestServices.GetRequiredService<CampoAccess>();
        var actor = await access.FromPrincipal(User);
        var materials = dto?.Materiales ?? [];
        var qty = dto?.CantidadUsada ?? orden.CantidadSugerida;
        if (!double.IsFinite(qty) || qty < 0) throw new CampoException("Cantidad de material no valida.");
        if (dto?.Materiales == null && qty > 0 && orden.InsumoSugerido != null)
            materials.Add(new(orden.InsumoSugerido.Id, qty.ToString(System.Globalization.CultureInfo.InvariantCulture), orden.InsumoSugerido.Unidad));
        var key = dto?.Idempotencia ?? new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("orden:" + id))[..16]);
        var work = await HttpContext.RequestServices.GetRequiredService<TrabajoService>().Complete(actor, new TrabajoCommand {
            Idempotencia = key, OrdenId = id, Actividad = orden.TipoLabor, Observaciones = dto?.NotasOperario ?? orden.DescripcionTarea,
            Horas = dto?.HorasReales ?? Math.Max(orden.HorasEstimadas, 0.01), Materiales = materials
        });
        var labor = await _context.Labores.FirstAsync(l => l.Id == work.LaborId);
        // Control interno: un riego en un cuartel con nodos reales queda pendiente de verificacion con sensor
        await VerificacionRiegoService.IniciarParaLaborAsync(_context, labor);
        return Ok(new { mensaje = "Trabajo guardado y materiales registrados. Las mediciones deben llegar desde los sensores.", ordenId = id, laborId = work.LaborId, costoTotalBob = actor.Admin ? labor.CostoTotalBob : 0m });
    }
}

public class CrearOrdenDto
{
    public int ParcelaId { get; set; }
    public int? OperarioAsignadoId { get; set; }
    public string TipoLabor { get; set; } = "Riego por Goteo";
    public string DescripcionTarea { get; set; } = string.Empty;
    public double HorasEstimadas { get; set; } = 3.0;
    public double? VolumenAguaM3 { get; set; }
    public int? InsumoSugeridoId { get; set; }
    public double CantidadSugerida { get; set; }
    public string Prioridad { get; set; } = "Normal";
}

public class CompletarOrdenDto
{
    public Guid? Idempotencia { get; set; }
    public List<MaterialInput>? Materiales { get; set; }
    public double? HorasReales { get; set; }
    public double? CantidadUsada { get; set; }
    public string? NotasOperario { get; set; }
}
