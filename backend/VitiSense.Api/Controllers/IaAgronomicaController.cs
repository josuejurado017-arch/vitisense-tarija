using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using VitiSense.Api.Data;
using VitiSense.Api.Models;
using VitiSense.Api.Services;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/ia")]
[Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
public class IaAgronomicaController : ControllerBase
{
    private readonly IaAgronomicaService _iaService;
    private readonly VitiSenseDbContext _context;

    public IaAgronomicaController(IaAgronomicaService iaService, VitiSenseDbContext context)
    {
        _iaService = iaService;
        _context = context;
    }

    [HttpGet("analisis-actual")]
    public async Task<IActionResult> ObtenerAnalisisActual([FromQuery] string lang = "es", [FromQuery] int? fincaId = null)
    {
        var resultado = await _iaService.EjecutarAnalisisActualAsync(lang, fincaId);
        return Ok(resultado);
    }

    [HttpGet("benchmark")]
    public async Task<IActionResult> ObtenerBenchmark([FromQuery] string lang = "es", [FromQuery] int? fincaId = null)
    {
        var benchmark = await _iaService.EjecutarBenchmarkComparativoAsync(lang, fincaId);
        return Ok(benchmark);
    }

    /// <summary>
    /// Decision Human-in-the-Loop con firma profesional.
    /// Si se aprueba, genera automaticamente una Orden de Trabajo para el operario de campo.
    /// </summary>
    [HttpPost("recomendaciones/{id}/decidir")]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> DecidirRecomendacion(int id, [FromBody] DecisionIaDto dto)
    {
        var rec = await _context.RecomendacionesIa
            .Include(r => r.Parcela)
            .FirstOrDefaultAsync(r => r.Id == id);

        if (rec == null)
        {
            return NotFound(new { mensaje = $"Recomendacion IA con ID {id} no encontrada." });
        }

        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var matriculaClaim = User.FindFirst("matricula")?.Value;
        var nombreClaim = User.FindFirst(ClaimTypes.Name)?.Value ?? "Responsable";

        int? userId = int.TryParse(userIdClaim, out var parsed) ? parsed : null;
        string firma = !string.IsNullOrWhiteSpace(dto.MatriculaFirma)
            ? dto.MatriculaFirma.Trim()
            : (!string.IsNullOrWhiteSpace(matriculaClaim) ? matriculaClaim : $"USR-{userId}");

        rec.EstadoAprobacion = dto.Aprobar ? "Aprobada" : "Rechazada";
        rec.UsuarioAprobadorId = userId;
        rec.MatriculaFirma = firma;
        rec.FechaDecisionUtc = DateTime.UtcNow;
        rec.ComentarioHumano = string.IsNullOrWhiteSpace(dto.Comentario)
            ? (dto.Aprobar ? $"Aprobada en bucle humano por {nombreClaim}." : $"Rechazada por criterio agronomico de {nombreClaim}.")
            : dto.Comentario.Trim();

        OrdenTrabajo? ordenCreada = null;
        if (dto.Aprobar)
        {
            var fincaId = rec.Parcela?.FincaId;
            var opAsignado = await _context.Operarios
                .Where(o => (!o.FincaId.HasValue || o.FincaId == fincaId) && (!o.ParcelaId.HasValue || o.ParcelaId == rec.ParcelaId))
                .OrderByDescending(o => o.FincaId == fincaId)
                .ThenByDescending(o => o.Cargo.Contains("Regador"))
                .ThenBy(o => o.Id).FirstOrDefaultAsync();
            var insumoSugerido = rec.DosisRecomendadaM3 > 0
                ? await _context.Insumos.FirstOrDefaultAsync(i => i.Categoria == "Fertilizante")
                : await _context.Insumos.FirstOrDefaultAsync(i => i.Categoria == "Fitosanitario");

            var countOrdenes = await _context.OrdenesTrabajo.CountAsync();
            var codigo = $"OT-{DateTime.UtcNow:yyyy}-{200 + countOrdenes + 1}";

            ordenCreada = new OrdenTrabajo
            {
                CodigoOrden = codigo,
                ParcelaId = rec.ParcelaId,
                OperarioAsignadoId = opAsignado?.Id,
                TipoLabor = rec.DosisRecomendadaM3 > 0 ? "Riego por Goteo" : "Control Fitosanitario",
                DescripcionTarea = rec.DosisRecomendadaM3 > 0
                    ? $"[IA Aprobada] Aplicar {rec.DosisRecomendadaM3} m3 ({rec.HorasRiegoRecomendadas} h) en {rec.Parcela?.Nombre}. Proyeccion 48h: {rec.HumedadProyectada48hPct}%."
                    : $"[IA Aprobada] Monitoreo y control preventivo de {rec.PlagaObjetivo} ({rec.IndiceRiesgoFungicoPct}% riesgo) en {rec.Parcela?.Nombre}.",
                HorasEstimadas = rec.HorasRiegoRecomendadas > 0 ? rec.HorasRiegoRecomendadas : 2.5,
                VolumenAguaM3 = rec.DosisRecomendadaM3 > 0 ? rec.DosisRecomendadaM3 : null,
                InsumoSugeridoId = insumoSugerido?.Id,
                CantidadSugerida = rec.DosisRecomendadaM3 > 0 ? 15.0 : 5.0,
                Prioridad = rec.NivelRiesgo is "Critico" or "Alto" ? "Urgente" : "Alta",
                Estado = "Pendiente",
                Origen = "IA_Aprobada",
                FirmaAutorizacion = firma,
                RecomendacionIaId = rec.Id,
                FechaCreacionUtc = DateTime.UtcNow
            };
            await _context.OrdenesTrabajo.AddAsync(ordenCreada);
        }

        await _context.SaveChangesAsync();

        return Ok(new
        {
            mensaje = dto.Aprobar
                ? $"Recomendacion aprobada con firma {firma}. Se emitio la orden {ordenCreada?.CodigoOrden} para el operario de campo."
                : $"Recomendacion rechazada y registrada en auditoria con firma {firma}.",
            recomendacionId = rec.Id,
            estadoAprobacion = rec.EstadoAprobacion,
            firma,
            ordenGenerada = ordenCreada != null ? new { ordenCreada.Id, ordenCreada.CodigoOrden, ordenCreada.TipoLabor } : null
        });
    }
}

public class DecisionIaDto
{
    public bool Aprobar { get; set; }
    public string? MatriculaFirma { get; set; }
    public string? Comentario { get; set; }
}
