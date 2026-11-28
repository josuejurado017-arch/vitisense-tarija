using System.Text.Json.Serialization;

namespace VitiSense.Api.Models;

public class NodoCampo
{
    public bool GeografiaVerificada { get; set; }
    public int Id { get; set; }
    public int FincaId { get; set; } = 1;

    [JsonIgnore]
    public FincaVinedo? Finca { get; set; }

    public int? ParcelaId { get; set; }

    public string CodigoNodo { get; set; } = string.Empty; // GW-01, V-01..V-12, CAB-01..08, MNT-01..06
    public double Latitud { get; set; }
    public double Longitud { get; set; }
    public double PosicionX3D { get; set; }
    public double PosicionZ3D { get; set; }
    public int NivelCascada { get; set; } // 0=Gateway, 1..4=Repetidores/Hojas
    public int? NodoPadreId { get; set; }
    
    [JsonIgnore]
    public NodoCampo? NodoPadre { get; set; }

    public int? NodoPadreRespaldoId { get; set; }
    
    [JsonIgnore]
    public NodoCampo? NodoPadreRespaldo { get; set; }

    public bool TieneSensorHumoMq2 { get; set; } // Solo nodos perimetrales
    public int PorcentajeBateria { get; set; } // 0..100% (18650 + Panel)
    public int RssiDbm { get; set; } // dBm e.g. -72
    public int CicloDeepSleepMin { get; set; } = 20; // 15..30 min
    public string Estado { get; set; } = "Activo"; // Activo, DeepSleep, AlertaIncendio, PerdidaSincronia

    [JsonIgnore]
    public ICollection<LecturaTelemetria> Lecturas { get; set; } = new List<LecturaTelemetria>();

    [JsonIgnore]
    public ICollection<AlertaPerimetral> Alertas { get; set; } = new List<AlertaPerimetral>();
}
