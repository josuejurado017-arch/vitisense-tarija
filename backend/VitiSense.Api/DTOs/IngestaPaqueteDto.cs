namespace VitiSense.Api.DTOs;

public class TramaNodoDto
{
    public string CodigoNodo { get; set; } = string.Empty;
    public double TemperaturaSueloC { get; set; }
    public double HumedadSueloPct { get; set; }
    public double TemperaturaAmbienteC { get; set; }
    public double HumedadAmbientePct { get; set; }
    public double GasHumoPpm { get; set; }
    public double LluviaMm { get; set; }
    public double VoltajeBateria { get; set; }
    public int PorcentajeBateria { get; set; }
    public int RssiDbm { get; set; }
    public byte FlagsEstado { get; set; }
}

public class IngestaPaqueteDto
{
    public string GatewayId { get; set; } = "GW-01";
    public int SlotId { get; set; } = 1;
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public List<TramaNodoDto> Tramas { get; set; } = new();
}

/// <summary>
/// Lote de paquetes historicos almacenados en la memoria flash/SD del Gateway cuando no habia internet rural.
/// </summary>
public class IngestaLoteOfflineDto
{
    public string GatewayId { get; set; } = "GW-01";
    public string? OrigenMemoria { get; set; } = "SD_FLASH_BUFFER";
    public List<IngestaPaqueteDto> Paquetes { get; set; } = new();
}
