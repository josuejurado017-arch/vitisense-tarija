namespace VitiSense.Api.Models;

/// <summary>
/// Ticket de soporte tecnico de hardware (Flujo Cliente Bodega -> Proveedor VitiSense).
/// Permite reportar fallas en nodos ESP32 o Gateways sin exponer configuracion de IPs al cliente.
/// </summary>
public class TicketSoporteHardware
{
    public int Id { get; set; }
    public string CodigoTicket { get; set; } = string.Empty; // ej. SUP-2026-001
    public string CodigoDispositivo { get; set; } = string.Empty; // ej. V-07, GW-01
    public string TipoFalla { get; set; } = "SinRespuesta"; // BateriaDegradada | SinRespuesta | SensorDescalibrado | DanoFisico | AlertaFalsaMQ2
    public string Descripcion { get; set; } = string.Empty;
    public string ReportadoPor { get; set; } = string.Empty;
    public string RolReportante { get; set; } = string.Empty;
    public DateTime FechaUtc { get; set; } = DateTime.UtcNow;
    public string Estado { get; set; } = "Abierto"; // Abierto | Resuelto
    public string? ResueltoPor { get; set; }
    public string? NotasResolucion { get; set; }
    public DateTime? FechaResolucionUtc { get; set; }
}
