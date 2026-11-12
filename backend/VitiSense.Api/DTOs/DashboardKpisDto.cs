namespace VitiSense.Api.DTOs;

public class ParcelaHumedadKpi
{
    public int ParcelaId { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string VariedadUva { get; set; } = string.Empty;
    public double HumedadActualPromedioPct { get; set; }
    public double UmbralMinimoPct { get; set; }
    public bool EnRiesgoEstres { get; set; }
}

public class DashboardKpisDto
{
    // Nodos & Red ESP-NOW
    public int TotalNodos { get; set; }
    public int NodosActivos { get; set; }
    public int NodosDeepSleep { get; set; }
    public int NodosAlertaIncendio { get; set; }
    public double BateriaPromedioPct { get; set; }
    public double RssiPromedioDbm { get; set; }

    // Telemetría General
    public double TemperaturaAmbientePromedioC { get; set; }
    public double HumedadAmbientePromedioPct { get; set; }
    public double TemperaturaSueloPromedioC { get; set; }
    public double HumedadSueloPromedioPct { get; set; }

    // Alertas
    public int TotalAlertasActivas { get; set; }
    public int AlertasIncendioActivas { get; set; }
    public int AlertasEstresHidricoActivas { get; set; }

    // Control Agronómico
    public int TotalParcelas { get; set; }
    public List<ParcelaHumedadKpi> HumedadPorParcela { get; set; } = new();
    public int InsumosBajoStockMinimo { get; set; }
    public double GradosBrixPromedio { get; set; }
    public decimal CostoTotalLaboresBob { get; set; }
}
