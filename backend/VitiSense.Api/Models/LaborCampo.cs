using System.Text.Json.Serialization;

namespace VitiSense.Api.Models;

public class LaborCampo
{
    public int Id { get; set; }
    public int ParcelaId { get; set; }
    
    public ParcelaVinedo? Parcela { get; set; }

    public int OperarioId { get; set; }
    
    public Operario? Operario { get; set; }

    public string TipoLabor { get; set; } = string.Empty; // Riego por Goteo, Fertirriego, Control Fitosanitario, Mantenimiento Nodos
    public DateTime FechaUtc { get; set; } = DateTime.UtcNow;
    public double Horas { get; set; }

    public int? InsumoId { get; set; }
    
    public InsumoAgricola? Insumo { get; set; }

    public double CantidadUsada { get; set; }
    public decimal CostoTotalBob { get; set; }
    public string? Notas { get; set; }

    // Auditoría de Usuario del Sistema que registró la labor
    public int? UsuarioId { get; set; }
    public UsuarioSistema? Usuario { get; set; }

    // Control interno con sensores reales (solo riegos en cuarteles con nodos del enlace en vivo)
    public string? VerificacionSensor { get; set; } // Pendiente | Verificado | NoVerificado
    public double? HumedadAntesPct { get; set; }
    public double? HumedadDespuesPct { get; set; }
    public DateTime? FechaVerificacionUtc { get; set; }
}
