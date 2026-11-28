using System.Text.Json.Serialization;

namespace VitiSense.Api.Models;

public class ParcelaVinedo
{
    public int Id { get; set; }
    public int FincaId { get; set; } = 1;
    public string? GeoJson { get; set; }
    public DateTime? GeografiaVerificadaUtc { get; set; }

    [JsonIgnore]
    public FincaVinedo? Finca { get; set; }

    public string Nombre { get; set; } = string.Empty; // Cuartel Santa Ana Norte, etc.
    public string VariedadUva { get; set; } = string.Empty; // Syrah, Tannat, Moscatel de Alejandría
    public double Hectareas { get; set; }
    public double UmbralHumedadMinPct { get; set; }

    [JsonIgnore]
    public ICollection<LaborCampo> Labores { get; set; } = new List<LaborCampo>();

    [JsonIgnore]
    public ICollection<LoteCosecha> Lotes { get; set; } = new List<LoteCosecha>();
}
