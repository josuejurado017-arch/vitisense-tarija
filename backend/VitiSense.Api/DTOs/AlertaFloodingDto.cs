namespace VitiSense.Api.DTOs;

public class AlertaFloodingDto
{
    public string CodigoNodo { get; set; } = string.Empty;
    public string MensajeIdUnico { get; set; } = string.Empty;
    public string TipoAlerta { get; set; } = "IncendioFlooding";
    public double ValorDetectado { get; set; }
    public double? TemperaturaAmbienteC { get; set; }
    public double? GasHumoPpm { get; set; }
    public DateTime? FechaHoraUtc { get; set; }
}
