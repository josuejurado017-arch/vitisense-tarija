using System.Text.Json.Serialization;

namespace VitiSense.Api.Models;

public class Operario
{
    public int Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string Ci { get; set; } = string.Empty;
    public string Cargo { get; set; } = string.Empty; // Enólogo, Regador, Técnico Redes/Dron, Podador

    [JsonIgnore]
    public ICollection<LaborCampo> Labores { get; set; } = new List<LaborCampo>();
}
