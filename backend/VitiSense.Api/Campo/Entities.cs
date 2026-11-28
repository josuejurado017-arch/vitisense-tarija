namespace VitiSense.Api.Campo;

public class CampoAudit
{
    public long Id { get; set; }
    public int? UsuarioId { get; set; }
    public int? OperarioId { get; set; }
    public long? TelegramUserId { get; set; }
    public string Accion { get; set; } = "";
    public string Detalle { get; set; } = "";
    public DateTime FechaUtc { get; set; } = DateTime.UtcNow;
}
public class OperarioParcela
{
    public int OperarioId { get; set; }
    public int ParcelaId { get; set; }
}
public class TelegramInvitacion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int OperarioId { get; set; }
    public string TokenHash { get; set; } = "";
    public string TelefonoHash { get; set; } = "";
    public int CreadorId { get; set; }
    public DateTime CreadaUtc { get; set; } = DateTime.UtcNow;
    public DateTime VenceUtc { get; set; }
    public DateTime? UsadaUtc { get; set; }
    public bool Revocada { get; set; }
}
public class TelegramVinculo
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int UsuarioId { get; set; }
    public int OperarioId { get; set; }
    public long TelegramUserId { get; set; }
    public long TelegramChatId { get; set; }
    public bool Activo { get; set; } = true;
    public DateTime FechaUtc { get; set; } = DateTime.UtcNow;
    public DateTime? RevocadoUtc { get; set; }
}
public class TelegramConversacion
{
    public long Id { get; set; } // TelegramUserId, no coincide con UsuarioId/OperarioId.
    public long ChatId { get; set; }
    public Guid? InvitacionId { get; set; }
    public string Estado { get; set; } = "Menu";
    public string Datos { get; set; } = "{}";
    public DateTime ActualizadaUtc { get; set; } = DateTime.UtcNow;
}
public class TelegramUpdateProcesado { public long Id { get; set; } public DateTime FechaUtc { get; set; } = DateTime.UtcNow; }
public class TelegramCursor { public string Id { get; set; } = ""; public long Offset { get; set; } }
public class TelegramSalida
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Clave { get; set; } = Guid.NewGuid().ToString("N");
    public int? OperarioId { get; set; }
    public Guid? VinculoId { get; set; }
    public long ChatId { get; set; }
    public string Metodo { get; set; } = "sendMessage";
    public string Payload { get; set; } = "{}";
    public string Estado { get; set; } = "Pendiente";
    public int Intentos { get; set; }
    public DateTime ProximoUtc { get; set; } = DateTime.UtcNow;
    public DateTime CreadaUtc { get; set; } = DateTime.UtcNow;
    public DateTime? EnviadaUtc { get; set; }
    public DateTime? RecibidaUtc { get; set; }
    public long? MensajeExternoId { get; set; }
}
public class IncidenciaCampo
{
    public int Id { get; set; }
    public Guid Idempotencia { get; set; }
    public string Codigo { get; set; } = "INC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
    public int FincaId { get; set; }
    public int ParcelaId { get; set; }
    public int? LoteCosechaId { get; set; }
    public int? OrdenId { get; set; }
    public int OperarioId { get; set; }
    public int UsuarioId { get; set; }
    public string Categoria { get; set; } = "Otro";
    public string Descripcion { get; set; } = "";
    public string Prioridad { get; set; } = "Normal";
    public string Estado { get; set; } = "Abierta";
    public int? ResponsableId { get; set; }
    public DateTime FechaHechoUtc { get; set; } = DateTime.UtcNow;
    public DateTime FechaRegistroUtc { get; set; } = DateTime.UtcNow;
    public double? Latitud { get; set; }
    public double? Longitud { get; set; }
    public bool UbicacionVerificada { get; set; }
}
public class PropuestaCampo
{
    public int Id { get; set; }
    public int IncidenciaId { get; set; }
    public int UsuarioId { get; set; }
    public int? OperarioId { get; set; }
    public string Origen { get; set; } = "Operario";
    public string Descripcion { get; set; } = "";
    public string Estado { get; set; } = "Pendiente";
    public DateTime FechaUtc { get; set; } = DateTime.UtcNow;
    public int? AprobadorId { get; set; }
    public DateTime? AprobadaUtc { get; set; }
}
public class TrabajoCampo
{
    public int Id { get; set; }
    public Guid Idempotencia { get; set; }
    public int LaborId { get; set; }
    public int ParcelaId { get; set; }
    public int? OrdenId { get; set; }
    public int? IncidenciaId { get; set; }
    public int? PropuestaId { get; set; }
    public int OperarioId { get; set; }
    public int UsuarioId { get; set; }
    public string Actividad { get; set; } = "";
    public string Observaciones { get; set; } = "";
    public string Resultado { get; set; } = "Pendiente de verificacion";
    public string Verificacion { get; set; } = "Pendiente";
    public DateTime InicioUtc { get; set; }
    public DateTime FinUtc { get; set; } = DateTime.UtcNow;
    public int? VerificadorId { get; set; }
    public DateTime? VerificadaUtc { get; set; }
}
public class ConsumoCampo
{
    public int Id { get; set; }
    public int TrabajoId { get; set; }
    public int InsumoId { get; set; }
    public decimal Cantidad { get; set; }
    public string Unidad { get; set; } = "";
    public decimal CostoUnitarioBob { get; set; }
    // El inventario actual no dispone de almacenes ni lotes de inventario. No se inventan.
    public string? Almacen { get; set; }
    public string? LoteInventario { get; set; }
}
public class MovimientoCampo
{
    public long Id { get; set; }
    public Guid Idempotencia { get; set; }
    public int ConsumoId { get; set; }
    public int InsumoId { get; set; }
    public int TrabajoId { get; set; }
    public int UsuarioId { get; set; }
    public int OperarioId { get; set; }
    public decimal Delta { get; set; }
    public string Motivo { get; set; } = "Consumo confirmado";
    public DateTime FechaUtc { get; set; } = DateTime.UtcNow;
}
public class AdjuntoCampo
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int ParcelaId { get; set; }
    public int UsuarioId { get; set; }
    public int? IncidenciaId { get; set; }
    public int? TrabajoId { get; set; }
    public int? MuestraId { get; set; }
    public string Nombre { get; set; } = "evidencia";
    public string Mime { get; set; } = "";
    public byte[]? Contenido { get; set; }
    public string? TelegramFileId { get; set; }
    public string Estado { get; set; } = "Pendiente";
    public int Intentos { get; set; }
    public DateTime FechaUtc { get; set; } = DateTime.UtcNow;
}
public class MuestraSueloCampo
{
    public int Id { get; set; }
    public int ParcelaId { get; set; }
    public int? LoteCosechaId { get; set; }
    public int UsuarioId { get; set; }
    public DateTime FechaTomaUtc { get; set; }
    public decimal? ProfundidadCm { get; set; }
    public string Resultados { get; set; } = "[]"; // [{parametro,resultado,unidad,metodo,origen,fecha}]
    public string Estado { get; set; } = "PendienteRevision";
    public int? RevisorId { get; set; }
    public DateTime? RevisadaUtc { get; set; }
    public double? Latitud { get; set; }
    public double? Longitud { get; set; }
    public bool UbicacionVerificada { get; set; }
}
