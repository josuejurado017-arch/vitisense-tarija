namespace VitiSense.Api.Models;

public class GatewayDispositivo
{
    public int Id { get; set; }
    public string CodigoGateway { get; set; } = string.Empty; // ej. GW-01
    public string NombreUbicacion { get; set; } = string.Empty; // ej. Torre Central Tolomosa
    public string DireccionIpLocal { get; set; } = "192.168.1.50";
    public int PuertoHttp { get; set; } = 80;
    public string ModoComunicacion { get; set; } = "PushDesdeGateway"; // PushDesdeGateway | PollingHaciaIp
    public string ApiKey { get; set; } = string.Empty;
    public int IntervaloSincronizacionMin { get; set; } = 20;
    public DateTime? UltimaConexionUtc { get; set; }
    public string Estado { get; set; } = "EnLinea"; // EnLinea | OfflineBuffer | Desconectado
    public string? NotasTecnicas { get; set; }
}
