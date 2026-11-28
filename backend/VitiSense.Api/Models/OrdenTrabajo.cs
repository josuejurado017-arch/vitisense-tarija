namespace VitiSense.Api.Models;

public class OrdenTrabajo
{
    public int Id { get; set; }
    public string CodigoOrden { get; set; } = string.Empty; // ej. OT-2026-001
    public int ParcelaId { get; set; }
    public ParcelaVinedo? Parcela { get; set; }

    public int? OperarioAsignadoId { get; set; }
    public Operario? OperarioAsignado { get; set; }

    public string TipoLabor { get; set; } = "Riego por Goteo";
    public string DescripcionTarea { get; set; } = string.Empty;
    public double HorasEstimadas { get; set; } = 3.0;
    public double? VolumenAguaM3 { get; set; }

    public int? InsumoSugeridoId { get; set; }
    public InsumoAgricola? InsumoSugerido { get; set; }
    public double CantidadSugerida { get; set; }

    public string Prioridad { get; set; } = "Normal"; // Normal | Alta | Urgente
    public string Estado { get; set; } = "Pendiente"; // Pendiente | EnProgreso | Completada
    public DateTime? FechaInicioUtc { get; set; }
    public int? IncidenciaId { get; set; }
    public int? PropuestaId { get; set; }
    public string Origen { get; set; } = "Manual"; // IA_Aprobada | Manual
    public string? FirmaAutorizacion { get; set; }
    public int? RecomendacionIaId { get; set; }

    public DateTime FechaCreacionUtc { get; set; } = DateTime.UtcNow;
    public DateTime? FechaCompletadaUtc { get; set; }
    public int? UsuarioCompletadoId { get; set; }
    public UsuarioSistema? UsuarioCompletado { get; set; }
}
