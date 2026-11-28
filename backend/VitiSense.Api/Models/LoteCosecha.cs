using System.Text.Json.Serialization;

namespace VitiSense.Api.Models;

public class LoteCosecha
{
    public int Id { get; set; }
    public int FincaId { get; set; } = 1;

    [JsonIgnore]
    public FincaVinedo? Finca { get; set; }

    public int ParcelaId { get; set; }
    
    public ParcelaVinedo? Parcela { get; set; }

    public string CodigoLote { get; set; } = string.Empty; // LOTE-SYRAH-2026-A
    public double GradosBrixActuales { get; set; }
    public double RendimientoEstimadoKg { get; set; }
    public string EstadoFenologico { get; set; } = "Envero"; // Envero, Maduración, ListoCosecha
}
