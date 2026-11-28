using System.Text.Json.Serialization;

namespace VitiSense.Api.Models;

public class Operario
{
    public int Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string Ci { get; set; } = string.Empty;
    public string Cargo { get; set; } = string.Empty; // Enólogo, Regador, Técnico Redes/Dron, Podador
    public int? FincaId { get; set; }
    public int? ParcelaId { get; set; }
    public int? UsuarioId { get; set; }
    public bool Activo { get; set; } = true;
    [JsonIgnore] public string? Telefono { get; set; }
    [JsonIgnore] public int? TelefonoActualizadoPor { get; set; }
    [JsonIgnore] public DateTime? TelefonoActualizadoUtc { get; set; }

    [JsonIgnore]
    public FincaVinedo? Finca { get; set; }
    [JsonIgnore]
    public ParcelaVinedo? Parcela { get; set; }
    [JsonIgnore]
    public UsuarioSistema? Usuario { get; set; }

    [JsonIgnore]
    public ICollection<LaborCampo> Labores { get; set; } = new List<LaborCampo>();
}
