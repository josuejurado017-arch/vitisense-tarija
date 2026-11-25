namespace VitiSense.Api.Models;

public class RecomendacionIa
{
    public int Id { get; set; }
    public int ParcelaId { get; set; }
    public ParcelaVinedo? Parcela { get; set; }

    public DateTime FechaGeneracionUtc { get; set; } = DateTime.UtcNow;
    public double HumedadActualPct { get; set; }
    public double HumedadProyectada24hPct { get; set; }
    public double HumedadProyectada48hPct { get; set; }
    public double EvapotranspiracionMmDia { get; set; }
    public double IndiceRiesgoFungicoPct { get; set; }
    public string PlagaObjetivo { get; set; } = "Mildiu (Plasmopara viticola)";
    public string NivelRiesgo { get; set; } = "Bajo"; // Bajo | Moderado | Alto | Critico
    public double DosisRecomendadaM3 { get; set; }
    public double HorasRiegoRecomendadas { get; set; }
    public double ConfianzaModeloPct { get; set; }
    public string ExplicacionFactores { get; set; } = string.Empty;

    // Human-in-the-Loop (Supervisión Humana Obligatoria)
    public string EstadoAprobacion { get; set; } = "Pendiente"; // Pendiente | Aprobada | Rechazada
    public int? UsuarioAprobadorId { get; set; }
    public UsuarioSistema? UsuarioAprobador { get; set; }
    public string? MatriculaFirma { get; set; }
    public DateTime? FechaDecisionUtc { get; set; }
    public string? ComentarioHumano { get; set; }
}
