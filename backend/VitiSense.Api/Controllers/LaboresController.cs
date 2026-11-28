using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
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
    /// Registra una labor agronómica descontando automáticamente el stock del insumo utilizado.
    /// </summary>
    [HttpPost]
    [Authorize(Roles = $"{RolesUsuario.OperarioCampo},{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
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

        if ((operario.FincaId.HasValue && operario.FincaId != parcela.FincaId)
            || (operario.ParcelaId.HasValue && operario.ParcelaId != parcela.Id))
            return BadRequest(new { mensaje = "El operario no esta asignado a esa finca o parcela." });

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

        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!string.IsNullOrEmpty(userIdClaim) && int.TryParse(userIdClaim, out var userId))
        {
            labor.UsuarioId = userId;
        }

        await _context.Labores.AddAsync(labor);

        // Efecto físico en telemetría de campo:
        // Si se ejecuta Riego o Fertirriego, los sensores capacitivos de la parcela registran el incremento de humedad radicular.
        // Si se ejecuta Mantenimiento Nodos, se restablece la batería solar/18650 de los nodos del sector.
        var todosNodos = await _context.Nodos
            .Where(n => n.NivelCascada > 0 && n.FincaId == parcela.FincaId)
            .ToListAsync();
        var nodosParcela = todosNodos.Where(n => n.ParcelaId == parcela.Id).ToList();
        if (nodosParcela.Count == 0)
        {
            var nombreParcela = parcela.Nombre.ToLowerInvariant();
            nodosParcela = todosNodos.Where(n =>
                ((nombreParcela.Contains("norte") || nombreParcela.Contains("tolomosa")) && n.PosicionZ3D <= -22) ||
                ((nombreParcela.Contains("central") || nombreParcela.Contains("lazaretto")) && n.PosicionZ3D >= -18 && n.PosicionZ3D <= 32) ||
                ((nombreParcela.Contains("quebrada") || nombreParcela.Contains("perimetral") || nombreParcela.Contains("uriondo")) && n.PosicionZ3D >= 36)
            ).ToList();
        }

        // Nodos con hardware real: el sistema no inventa lecturas ni bateria; el riego se verifica con el sensor
        var idsReales = await VerificacionRiegoService.NodosRealesAsync(_context, nodosParcela.Select(n => n.Id));
        await VerificacionRiegoService.IniciarAsync(_context, labor, idsReales);
        nodosParcela = nodosParcela.Where(n => !idsReales.Contains(n.Id)).ToList();

        if (labor.TipoLabor.Contains("Riego", StringComparison.OrdinalIgnoreCase) ||
            labor.TipoLabor.Contains("Fertirriego", StringComparison.OrdinalIgnoreCase))
        {
            var rnd = new Random();
            foreach (var nodo in nodosParcela)
            {
                await _context.Lecturas.AddAsync(new LecturaTelemetria
                {
                    NodoId = nodo.Id,
                    FechaHoraUtc = DateTime.UtcNow,
                    TemperaturaSueloC = Math.Round(18.8 + rnd.NextDouble() * 1.4, 2),
                    HumedadSueloPct = Math.Round(Math.Max(parcela.UmbralHumedadMinPct + 6.5, 44.5) + rnd.NextDouble() * 2.5, 2),
                    TemperaturaAmbienteC = 23.4,
                    HumedadAmbientePct = 46.0,
                    GasHumoPpm = nodo.TieneSensorHumoMq2 ? 14.0 : 0.0,
                    VoltajeBateria = Math.Round(3.55 + (nodo.PorcentajeBateria / 100.0) * 0.65, 2),
                    FlagsEstado = 0b00000100
                });
            }

            var idsNodos = nodosParcela.Select(n => n.Id).ToList();
            var alertasHidricas = await _context.Alertas
                .Where(a => !a.Atendida && a.TipoAlerta == "EstresHidricoSevero" && idsNodos.Contains(a.NodoOrigenId))
                .ToListAsync();
            foreach (var al in alertasHidricas)
            {
                al.Atendida = true;
                al.FechaAtencionUtc = DateTime.UtcNow;
                al.UsuarioAtencionId = labor.UsuarioId;
            }
        }
        else if (labor.TipoLabor.Contains("Mantenimiento", StringComparison.OrdinalIgnoreCase))
        {
            var idsNodos = nodosParcela.Select(n => n.Id).ToList();
            foreach (var nodo in nodosParcela)
            {
                if (nodo.PorcentajeBateria < 85) nodo.PorcentajeBateria = 96;
                if (nodo.Estado == "DeepSleep" || nodo.Estado == "PerdidaSincronia") nodo.Estado = "Activo";
            }

            var alertasBat = await _context.Alertas
                .Where(a => !a.Atendida && a.TipoAlerta == "BateriaCritica" && idsNodos.Contains(a.NodoOrigenId))
                .ToListAsync();
            foreach (var al in alertasBat)
            {
                al.Atendida = true;
                al.FechaAtencionUtc = DateTime.UtcNow;
                al.UsuarioAtencionId = labor.UsuarioId;
            }
        }

        await _context.SaveChangesAsync();

        return StatusCode(201, new
        {
            mensaje = "Labor registrada con exito y stock descontado.",
            laborId = labor.Id,
            parcela = parcela.Nombre,
            operario = operario.Nombre,
            tipoLabor = labor.TipoLabor,
            insumoUtilizado = insumo != null ? insumo.Nombre : "Ninguno",
            stockRestante = insumo != null ? insumo.StockActual : (double?)null,
            costoTotalBob = User.IsInRole(RolesUsuario.OperarioCampo) ? 0m : labor.CostoTotalBob
        });
    }

    // Politica de inmutabilidad: no existe borrado fisico de labores de campo completadas (auditoria permanente).
}
