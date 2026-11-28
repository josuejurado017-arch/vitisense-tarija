using System.Text.Json.Serialization;

namespace VitiSense.Api.Models;

/// <summary>
/// Representa una finca / vinedo individual con su geometria poligonal irregular
/// y gateway IoT asignado (ej. Finca Santa Ana, Finca La Cabana, Finca El Monte).
/// </summary>
public class FincaVinedo
{
    public int Id { get; set; }
    public string Codigo { get; set; } = string.Empty;          // FIN-STA-ANA, FIN-LA-CABANA, FIN-EL-MONTE
    public string Nombre { get; set; } = string.Empty;          // Finca Santa Ana
    public string UbicacionTarija { get; set; } = string.Empty; // Santa Ana, Tarija
    public double SuperficieHa { get; set; }                    // 16.0, 11.5, 8.0
    public string PerfilTopografico { get; set; } = "PoligonoQuebrada"; // PoligonoQuebrada | ValleEnL | TerrazaRio
    public string VerticesPoligonoJson { get; set; } = "[]";    // JSON [[x,z], ...]
    public string GatewayAsignado { get; set; } = "GW-01";      // GW-01, GW-02, GW-03

    [JsonIgnore]
    public ICollection<ParcelaVinedo> Parcelas { get; set; } = new List<ParcelaVinedo>();

    [JsonIgnore]
    public ICollection<NodoCampo> Nodos { get; set; } = new List<NodoCampo>();

    [JsonIgnore]
    public ICollection<LoteCosecha> Lotes { get; set; } = new List<LoteCosecha>();
}
