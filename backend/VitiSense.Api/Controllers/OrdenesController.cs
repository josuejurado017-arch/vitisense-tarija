using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using VitiSense.Api.Data;
using VitiSense.Api.Models;
using VitiSense.Api.Services;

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
        var orden = await _context.OrdenesTrabajo
            .Include(o => o.Parcela)
            .Include(o => o.InsumoSugerido)
            .FirstOrDefaultAsync(o => o.Id == id);

        if (orden == null)
        {
            return NotFound(new { mensaje = $"Orden de trabajo {id} no encontrada." });
        }

        if (orden.Estado == "Completada")
        {
            return BadRequest(new { mensaje = $"La orden {orden.CodigoOrden} ya fue completada." });
        }

        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        int? userId = int.TryParse(userIdClaim, out var uid) ? uid : null;

        int operarioId = orden.OperarioAsignadoId
            ?? (await _context.Operarios.FirstAsync()).Id;

        double cantidadFinal = dto?.CantidadUsada ?? orden.CantidadSugerida;
        double horasFinal = dto?.HorasReales ?? orden.HorasEstimadas;
        decimal costoTotal = 0;

        if (orden.InsumoSugerido != null && cantidadFinal > 0)
        {
            if (orden.InsumoSugerido.StockActual < cantidadFinal)
            {
                return BadRequest(new
                {
                    mensaje = $"Stock insuficiente de {orden.InsumoSugerido.Nombre}. Disponible: {orden.InsumoSugerido.StockActual} {orden.InsumoSugerido.Unidad}."
                });
            }

            orden.InsumoSugerido.StockActual -= cantidadFinal;
            costoTotal = Convert.ToDecimal(cantidadFinal) * orden.InsumoSugerido.CostoUnitarioBob;
        }

        var labor = new LaborCampo
        {
            ParcelaId = orden.ParcelaId,
            OperarioId = operarioId,
            TipoLabor = orden.TipoLabor,
            FechaUtc = DateTime.UtcNow,
            Horas = horasFinal,
            InsumoId = orden.InsumoSugeridoId,
            CantidadUsada = cantidadFinal,
            CostoTotalBob = costoTotal,
            Notas = $"Orden {orden.CodigoOrden} ({orden.Origen}, Firma: {orden.FirmaAutorizacion}). {dto?.NotasOperario ?? orden.DescripcionTarea}",
            UsuarioId = userId
        };

        await _context.Labores.AddAsync(labor);

        orden.Estado = "Completada";
        orden.FechaCompletadaUtc = DateTime.UtcNow;
        orden.UsuarioCompletadoId = userId;

        // Efecto fisico sobre telemetria de la parcela afectada
        if (orden.Parcela != null)
        {
            var nodos = await _context.Nodos
                .Where(n => n.NivelCascada > 0 && n.FincaId == orden.Parcela.FincaId)
                .ToListAsync();
            var nodosParcela = nodos.Where(n => n.ParcelaId == orden.Parcela.Id).ToList();
            if (nodosParcela.Count == 0)
            {
                var np = orden.Parcela.Nombre.ToLowerInvariant();
                nodosParcela = nodos.Where(n =>
                    ((np.Contains("norte") || np.Contains("tolomosa")) && n.PosicionZ3D <= -22) ||
                    ((np.Contains("central") || np.Contains("lazaretto")) && n.PosicionZ3D >= -18 && n.PosicionZ3D <= 32) ||
                    ((np.Contains("quebrada") || np.Contains("perimetral") || np.Contains("uriondo")) && n.PosicionZ3D >= 36)
                ).ToList();
            }

            // Nodos con hardware real: sin lecturas ni bateria simuladas; el riego se verifica con el sensor
            var idsReales = await VerificacionRiegoService.NodosRealesAsync(_context, nodosParcela.Select(n => n.Id));
            await VerificacionRiegoService.IniciarAsync(_context, labor, idsReales);
            nodosParcela = nodosParcela.Where(n => !idsReales.Contains(n.Id)).ToList();

            var idsNodos = nodosParcela.Select(n => n.Id).ToList();

            if (orden.TipoLabor.Contains("Riego", StringComparison.OrdinalIgnoreCase) ||
                orden.TipoLabor.Contains("Fertirriego", StringComparison.OrdinalIgnoreCase))
            {
                var rnd = new Random();
                foreach (var nodo in nodosParcela)
                {
                    await _context.Lecturas.AddAsync(new LecturaTelemetria
                    {
                        NodoId = nodo.Id,
                        FechaHoraUtc = DateTime.UtcNow,
                        TemperaturaSueloC = Math.Round(18.6 + rnd.NextDouble() * 1.4, 2),
                        HumedadSueloPct = Math.Round(Math.Max(orden.Parcela.UmbralHumedadMinPct + 6.5, 45.0) + rnd.NextDouble() * 2.0, 2),
                        TemperaturaAmbienteC = 23.2,
                        HumedadAmbientePct = 45.0,
                        GasHumoPpm = nodo.TieneSensorHumoMq2 ? 14.0 : 0.0,
                        VoltajeBateria = Math.Round(3.55 + (nodo.PorcentajeBateria / 100.0) * 0.65, 2),
                        FlagsEstado = 0b00000100
                    });
                }

                var alertasHidricas = await _context.Alertas
                    .Where(a => !a.Atendida && a.TipoAlerta == "EstresHidricoSevero" && idsNodos.Contains(a.NodoOrigenId))
                    .ToListAsync();
                foreach (var al in alertasHidricas)
                {
                    al.Atendida = true;
                    al.FechaAtencionUtc = DateTime.UtcNow;
                    al.UsuarioAtencionId = userId;
                }
            }
            else if (orden.TipoLabor.Contains("Mantenimiento", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var nodo in nodosParcela)
                {
                    if (nodo.PorcentajeBateria < 85) nodo.PorcentajeBateria = 98;
                    if (nodo.Estado != "AlertaIncendio") nodo.Estado = "Activo";
                }

                var alertasBat = await _context.Alertas
                    .Where(a => !a.Atendida && a.TipoAlerta == "BateriaCritica" && idsNodos.Contains(a.NodoOrigenId))
                    .ToListAsync();
                foreach (var al in alertasBat)
                {
                    al.Atendida = true;
                    al.FechaAtencionUtc = DateTime.UtcNow;
                    al.UsuarioAtencionId = userId;
                }
            }
        }

        await _context.SaveChangesAsync();

        return Ok(new
        {
            mensaje = $"Orden {orden.CodigoOrden} completada. Inventario descontado y bitacora actualizada.",
            ordenId = orden.Id,
            laborId = labor.Id,
            costoTotalBob = costoTotal
        });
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
    public double? HorasReales { get; set; }
    public double? CantidadUsada { get; set; }
    public string? NotasOperario { get; set; }
}
