using System.Text.Json.Serialization;

namespace VitiSense.Api.Models;

/// <summary>
/// Modelo comercial B2B de 3 roles:
/// - OperarioCampo: Trabajador de vinedo (ejecucion en campo en 2 toques, sin costos ni hardware).
/// - AdminEnologoBodega: Cliente (Dueno / Enologo de la bodega, gestion integral de negocio + reporte de fallas).
/// - SoporteIoTVitiSense: Proveedor tecnologico (acceso exclusivo a Gateways, IPs, ApiKeys, nodos ESP32 y tickets de soporte).
/// </summary>
public static class RolesUsuario
{
    public const string OperarioCampo = "OperarioCampo";
    public const string AdminEnologoBodega = "AdminEnologoBodega";
    public const string SoporteIoTVitiSense = "SoporteIoTVitiSense";
}

public class UsuarioSistema
{
    public int Id { get; set; }
    public string NombreCompleto { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;

    [JsonIgnore]
    public string PasswordHash { get; set; } = string.Empty;

    public string Rol { get; set; } = RolesUsuario.OperarioCampo;
    public string? MatriculaProfesional { get; set; }
    public bool Activo { get; set; } = true;
    public DateTime? UltimoAccesoUtc { get; set; }
    public DateTime CreadoUtc { get; set; } = DateTime.UtcNow;

    [JsonIgnore]
    public List<LaborCampo> LaboresRegistradas { get; set; } = new();

    [JsonIgnore]
    public List<AlertaPerimetral> AlertasAtendidas { get; set; } = new();
}
