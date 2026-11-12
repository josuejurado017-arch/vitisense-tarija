namespace VitiSense.Api.Models;

public class InsumoAgricola
{
    public int Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string Categoria { get; set; } = string.Empty; // Fertilizante, Fitosanitario, RepuestoRiego, Combustible
    public double StockActual { get; set; }
    public string Unidad { get; set; } = string.Empty; // L, Kg, Unidades, m
    public double StockMinimo { get; set; }
    public decimal CostoUnitarioBob { get; set; }
}
