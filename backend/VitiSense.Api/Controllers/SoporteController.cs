using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using VitiSense.Api.Data;
using VitiSense.Api.Models;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class SoporteController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public SoporteController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet("tickets")]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> GetTickets()
    {
        var tickets = await _context.TicketsSoporte
            .AsNoTracking()
            .OrderBy(t => t.Estado == "Resuelto" ? 1 : 0)
            .ThenByDescending(t => t.FechaUtc)
            .ToListAsync();

        return Ok(tickets);
    }

    /// <summary>
    /// Reporte de falla de hardware enviado por el Cliente (AdminEnologoBodega) hacia el Proveedor (SoporteIoTVitiSense).
    /// </summary>
    [HttpPost("tickets")]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> CrearTicket([FromBody] CrearTicketSoporteDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.CodigoDispositivo) || string.IsNullOrWhiteSpace(dto.Descripcion))
        {
            return BadRequest(new { mensaje = "CodigoDispositivo y Descripcion son obligatorios." });
        }

        var nombre = User.FindFirst(ClaimTypes.Name)?.Value ?? "Cliente Bodega";
        var rol = User.FindFirst(ClaimTypes.Role)?.Value ?? RolesUsuario.AdminEnologoBodega;
        var count = await _context.TicketsSoporte.CountAsync();

        var ticket = new TicketSoporteHardware
        {
            CodigoTicket = $"SUP-{DateTime.UtcNow:yyyy}-{(count + 1):D3}",
            CodigoDispositivo = dto.CodigoDispositivo.Trim().ToUpperInvariant(),
            TipoFalla = string.IsNullOrWhiteSpace(dto.TipoFalla) ? "SinRespuesta" : dto.TipoFalla.Trim(),
            Descripcion = dto.Descripcion.Trim(),
            ReportadoPor = nombre,
            RolReportante = rol,
            FechaUtc = DateTime.UtcNow,
            Estado = "Abierto"
        };

        await _context.TicketsSoporte.AddAsync(ticket);
        await _context.SaveChangesAsync();

        return StatusCode(201, new
        {
            mensaje = $"Ticket {ticket.CodigoTicket} creado y enviado al equipo de Soporte IoT VitiSense.",
            ticket
        });
    }

    /// <summary>
    /// Resolucion exclusiva por el Proveedor Tecnologico (SoporteIoTVitiSense).
    /// </summary>
    [HttpPut("tickets/{id}/resolver")]
    [Authorize(Roles = RolesUsuario.SoporteIoTVitiSense)]
    public async Task<IActionResult> ResolverTicket(int id, [FromBody] ResolverTicketSoporteDto? dto)
    {
        var ticket = await _context.TicketsSoporte.FindAsync(id);
        if (ticket == null)
        {
            return NotFound(new { mensaje = $"Ticket de soporte {id} no encontrado." });
        }

        var tecnico = User.FindFirst(ClaimTypes.Name)?.Value ?? "Soporte VitiSense";

        ticket.Estado = "Resuelto";
        ticket.ResueltoPor = tecnico;
        ticket.FechaResolucionUtc = DateTime.UtcNow;
        ticket.NotasResolucion = string.IsNullOrWhiteSpace(dto?.NotasResolucion)
            ? $"Incidencia verificada y normalizada en campo por {tecnico}."
            : dto.NotasResolucion.Trim();

        // Si el ticket era sobre un nodo en mantenimiento/perdida, normalizar estado operativo si aplica
        var nodo = await _context.Nodos.FirstOrDefaultAsync(n => n.CodigoNodo.ToUpper() == ticket.CodigoDispositivo.ToUpper());
        if (nodo != null && nodo.Estado is "EnMantenimiento" or "PerdidaSincronia")
        {
            nodo.Estado = "Activo";
            if (nodo.PorcentajeBateria < 60) nodo.PorcentajeBateria = 98;
        }

        await _context.SaveChangesAsync();

        return Ok(new
        {
            mensaje = $"Ticket {ticket.CodigoTicket} marcado como resuelto por {tecnico}.",
            ticket
        });
    }
}

public class CrearTicketSoporteDto
{
    public string CodigoDispositivo { get; set; } = string.Empty;
    public string TipoFalla { get; set; } = "SinRespuesta";
    public string Descripcion { get; set; } = string.Empty;
}

public class ResolverTicketSoporteDto
{
    public string? NotasResolucion { get; set; }
}
