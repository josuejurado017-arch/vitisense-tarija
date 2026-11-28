using VitiSense.Api.Campo;

namespace VitiSense.Api.DTOs;

public class LaborCreateDto
{
    public Guid? Idempotencia { get; set; }
    public List<MaterialInput>? Materiales { get; set; }
    public int ParcelaId { get; set; }
    public int OperarioId { get; set; }
    public string TipoLabor { get; set; } = string.Empty;
    public DateTime? FechaUtc { get; set; }
    public double Horas { get; set; }
    public int? InsumoId { get; set; }
    public double CantidadUsada { get; set; }
    public decimal? CostoTotalBob { get; set; }
    public string? Notas { get; set; }
}
