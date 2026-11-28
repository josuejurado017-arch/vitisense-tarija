namespace VitiSense.Api.SantaAna;

public class CargoLaboral
{
    public int Id { get; set; }
    public string Nombre { get; set; } = "";
    public string Clave { get; set; } = "";
    public string? Descripcion { get; set; }
    public bool Activo { get; set; } = true;
}
public class AguaPunto
{
    public int Id { get; set; }
    public int? NodoId { get; set; }
    public int ParcelaId { get; set; }
    public string Nombre { get; set; } = "";
    public string Tipo { get; set; } = "Humedad";
    public string Unidad { get; set; } = "%";
    public decimal? Bajo { get; set; }
    public decimal? Critico { get; set; }
    public int VigenciaMin { get; set; } = 120;
    public decimal? CapacidadLitros { get; set; }
    // Solo cilindro vertical / prisma de seccion constante: area m2 * altura m * 1000.
    public decimal? AreaM2 { get; set; }
    public string? MetodoVolumen { get; set; }
}
public class AguaLectura
{
    public long Id { get; set; }
    public Guid Idempotencia { get; set; }
    public int PuntoId { get; set; }
    public decimal Valor { get; set; }
    public DateTime FechaUtc { get; set; }
    public string Origen { get; set; } = "Manual";
    public string Metodo { get; set; } = "";
    public int UsuarioId { get; set; }
}
public record ReglaCalidad(string Parametro, string Unidad, string Metodo, decimal? Min, decimal? Max,
    string? Esperado, int VigenciaHoras, int FrecuenciaHoras, bool Critico, string Referencia, int? ResponsableId = null);
public class PerfilCalidad
{
    public int Id { get; set; }
    public string Destino { get; set; } = "Mesa";
    public string Variedad { get; set; } = "";
    public string Campania { get; set; } = "";
    public int Version { get; set; }
    public string ReglasJson { get; set; } = "[]";
    public int CreadorId { get; set; }
    public int? AprobadorId { get; set; }
    public DateTime? AprobadaUtc { get; set; }
}
public class DestinoCosecha
{
    public int Id { get; set; }
    public int LoteId { get; set; }
    public string Codigo { get; set; } = "";
    public string Destino { get; set; } = "Mesa";
    public string Variedad { get; set; } = "";
    public string Campania { get; set; } = "";
    public decimal CantidadKg { get; set; }
    public int UsuarioId { get; set; }
}
public class ProduccionCosecha
{
    public int Id { get; set; } // LoteId; produccion real declarada, no rendimiento estimado.
    public decimal CantidadKg { get; set; }
    public string Evidencia { get; set; } = "";
    public int UsuarioId { get; set; }
}
public class ControlCalidad
{
    public long Id { get; set; }
    public int DestinoId { get; set; }
    public string Parametro { get; set; } = "";
    public decimal? Valor { get; set; }
    public string? Texto { get; set; }
    public string Unidad { get; set; } = "";
    public string Metodo { get; set; } = "";
    public string Evidencia { get; set; } = "";
    public DateTime FechaUtc { get; set; }
    public int UsuarioId { get; set; }
}
public class EvaluacionCalidad
{
    public long Id { get; set; }
    public int DestinoId { get; set; }
    public int PerfilId { get; set; }
    public string PerfilSnapshot { get; set; } = "";
    public string Resultado { get; set; } = "Pendiente";
    public string DetalleJson { get; set; } = "[]";
    public DateTime FechaUtc { get; set; } = DateTime.UtcNow;
    public int UsuarioId { get; set; }
}
