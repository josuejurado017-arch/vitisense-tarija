namespace VitiSense.Api.Data;

// Alcance resuelto desde la base de datos en cada peticion, nunca desde datos del cliente.
public sealed class CampoScope
{
    public int[] ParcelaIds { get; set; } = [];
    public bool Restringido { get; set; }
    public int? OperarioId { get; set; }
    public int? FincaId { get; set; }
    public int? ParcelaId { get; set; }
}
