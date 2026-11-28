using System.Text.Json.Serialization;

namespace VitiSense.Api.Models;

public class AlertaPerimetral
{
    public string Origen { get; set; } = "Desconocida";
    public int Id { get; set; }
    public int NodoOrigenId { get; set; }

    [JsonIgnore]
    public NodoCampo? NodoOrigen { get; set; }

    public DateTime FechaHoraUtc { get; set; } = DateTime.UtcNow;
    public string TipoAlerta { get; set; } = string.Empty; // IncendioFlooding, EstresHidricoSevero, BateriaCritica, DerivaSincronia, RiesgoMildiu
    public double ValorDetectado { get; set; }
    public string MensajeIdUnico { get; set; } = string.Empty; // Deduplicación flooding fuera de ciclo
    public bool Atendida { get; set; } = false;
    public DateTime? FechaAtencionUtc { get; set; }

    // Auditoría de usuario que atendió la alerta
    public int? UsuarioAtencionId { get; set; }
    public UsuarioSistema? UsuarioAtencion { get; set; }
}
