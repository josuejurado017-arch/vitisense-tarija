using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using VitiSense.Api.Data;
using VitiSense.Api.Models;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class GatewaysController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public GatewaysController(VitiSenseDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// SoporteIoTVitiSense recibe configuracion completa (IP, Puerto, ApiKey).
    /// Otros roles (Bodega Cliente) solo reciben estado de salud sin exponer IPs ni credenciales tecnicas.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var esSoporte = User.IsInRole(RolesUsuario.SoporteIoTVitiSense);
        var gateways = await _context.Gateways
            .AsNoTracking()
            .OrderBy(g => g.CodigoGateway)
            .ToListAsync();

        if (!esSoporte)
        {
            return Ok(gateways.Select(g => new
            {
                g.Id,
                g.CodigoGateway,
                g.NombreUbicacion,
                DireccionIpLocal = "PROTEGIDO (SOPORTE VITISENSE)",
                g.PuertoHttp,
                g.ModoComunicacion,
                ApiKey = "OCULTO",
                g.IntervaloSincronizacionMin,
                g.UltimaConexionUtc,
                g.Estado,
                g.NotasTecnicas
            }));
        }

        return Ok(gateways);
    }

    [HttpPost]
    [Authorize(Roles = RolesUsuario.SoporteIoTVitiSense)]
    public async Task<IActionResult> Create([FromBody] GatewayDispositivo dto)
    {
        if (string.IsNullOrWhiteSpace(dto.CodigoGateway) || string.IsNullOrWhiteSpace(dto.DireccionIpLocal))
        {
            return BadRequest(new { mensaje = "CodigoGateway y DireccionIpLocal son obligatorios." });
        }

        var code = dto.CodigoGateway.Trim().ToUpperInvariant();
        if (await _context.Gateways.AnyAsync(g => g.CodigoGateway.ToUpper() == code))
        {
            return Conflict(new { mensaje = $"Ya existe un gateway con codigo {code}." });
        }

        dto.CodigoGateway = code;
        dto.ApiKey = string.IsNullOrWhiteSpace(dto.ApiKey) ? GenerarApiKey(code) : dto.ApiKey.Trim();
        dto.PuertoHttp = dto.PuertoHttp <= 0 ? 80 : dto.PuertoHttp;
        dto.IntervaloSincronizacionMin = Math.Clamp(dto.IntervaloSincronizacionMin <= 0 ? 20 : dto.IntervaloSincronizacionMin, 1, 120);
        dto.Estado = string.IsNullOrWhiteSpace(dto.Estado) ? "EnLinea" : dto.Estado;

        await _context.Gateways.AddAsync(dto);
        await _context.SaveChangesAsync();

        return CreatedAtAction(nameof(GetAll), new { id = dto.Id }, dto);
    }

    [HttpPut("{id}")]
    [Authorize(Roles = RolesUsuario.SoporteIoTVitiSense)]
    public async Task<IActionResult> Update(int id, [FromBody] GatewayDispositivo dto)
    {
        var existing = await _context.Gateways.FindAsync(id);
        if (existing == null)
        {
            return NotFound(new { mensaje = $"Gateway con ID {id} no encontrado." });
        }

        existing.NombreUbicacion = dto.NombreUbicacion;
        existing.DireccionIpLocal = dto.DireccionIpLocal.Trim();
        existing.PuertoHttp = Math.Clamp(dto.PuertoHttp, 1, 65535);
        existing.ModoComunicacion = dto.ModoComunicacion;
        existing.IntervaloSincronizacionMin = Math.Clamp(dto.IntervaloSincronizacionMin, 1, 120);
        existing.Estado = dto.Estado;
        existing.NotasTecnicas = dto.NotasTecnicas;

        await _context.SaveChangesAsync();
        return Ok(existing);
    }

    [HttpPost("{id}/rotar-apikey")]
    [Authorize(Roles = RolesUsuario.SoporteIoTVitiSense)]
    public async Task<IActionResult> RotarApiKey(int id)
    {
        var gw = await _context.Gateways.FindAsync(id);
        if (gw == null)
        {
            return NotFound(new { mensaje = $"Gateway con ID {id} no encontrado." });
        }

        gw.ApiKey = GenerarApiKey(gw.CodigoGateway);
        await _context.SaveChangesAsync();

        return Ok(new
        {
            mensaje = $"API Key rotada para {gw.CodigoGateway}. Actualice el header X-Gateway-ApiKey en el firmware ESP32.",
            gateway = gw
        });
    }

    [HttpPost("{id}/probar-conexion")]
    [Authorize(Roles = RolesUsuario.SoporteIoTVitiSense)]
    public async Task<IActionResult> ProbarConexion(int id)
    {
        var gw = await _context.Gateways.FindAsync(id);
        if (gw == null)
        {
            return NotFound(new { mensaje = $"Gateway con ID {id} no encontrado." });
        }

        var host = $"{Request.Scheme}://{Request.Host}";
        var endpointPush = $"{host}/api/gateway/ingesta-paquete";
        var endpointOffline = $"{host}/api/gateway/ingesta-lote-offline";
        var endpointAlerta = $"{host}/api/gateway/alerta-flooding";

        string estadoPrueba;
        bool alcanzableDirecto = false;

        if (gw.ModoComunicacion == "PollingHaciaIp")
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(1200) };
                var resp = await http.GetAsync($"http://{gw.DireccionIpLocal}:{gw.PuertoHttp}/status");
                alcanzableDirecto = resp.IsSuccessStatusCode;
                estadoPrueba = alcanzableDirecto
                    ? $"Respuesta HTTP {(int)resp.StatusCode} desde {gw.DireccionIpLocal}:{gw.PuertoHttp}."
                    : $"El dispositivo respondio HTTP {(int)resp.StatusCode}.";
                if (alcanzableDirecto)
                {
                    gw.UltimaConexionUtc = DateTime.UtcNow;
                    gw.Estado = "EnLinea";
                    await _context.SaveChangesAsync();
                }
            }
            catch
            {
                estadoPrueba = $"Sin respuesta directa en {gw.DireccionIpLocal}:{gw.PuertoHttp} (normal si el ESP32 aun no esta en la misma subred LAN o usa modo Push).";
            }
        }
        else
        {
            estadoPrueba = "Modo PushDesdeGateway activo: el ESP32 inicia la conexion saliente hacia este servidor usando X-Gateway-ApiKey.";
        }

        var snippetEsp32 = $@"// Configuracion autogenerada para {gw.CodigoGateway} ({gw.NombreUbicacion})
const char* VITISENSE_ENDPOINT_LIVE    = ""{endpointPush}"";
const char* VITISENSE_ENDPOINT_OFFLINE = ""{endpointOffline}"";
const char* VITISENSE_ENDPOINT_ALERTA  = ""{endpointAlerta}"";
const char* VITISENSE_GATEWAY_ID       = ""{gw.CodigoGateway}"";
const char* VITISENSE_API_KEY          = ""{gw.ApiKey}"";
const int   SYNC_INTERVAL_MIN          = {gw.IntervaloSincronizacionMin};

// Ejemplo payload JSON HTTP POST (header X-Gateway-ApiKey)
const char* VITISENSE_PAYLOAD_SAMPLE = R""json({{
  ""gatewayId"": ""{gw.CodigoGateway}"",
  ""slotId"": 4,
  ""tramas"": [{{
    ""codigoNodo"": ""V-01"",
    ""temperaturaSueloC"": 20.5,
    ""humedadSueloPct"": 38.2,
    ""temperaturaAmbienteC"": 24.0,
    ""humedadAmbientePct"": 44.0,
    ""gasHumoPpm"": 0.0,
    ""lluviaMm"": 0.0,
    ""voltajeBateria"": 3.95,
    ""porcentajeBateria"": 92,
    ""rssiDbm"": -68,
    ""flagsEstado"": 4
  }}]
}})json"";";

        return Ok(new
        {
            gatewayId = gw.CodigoGateway,
            modo = gw.ModoComunicacion,
            direccionIpLocal = gw.DireccionIpLocal,
            puertoHttp = gw.PuertoHttp,
            alcanzableDirecto,
            diagnostico = estadoPrueba,
            endpoints = new { endpointPush, endpointOffline, endpointAlerta },
            snippetEsp32
        });
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = RolesUsuario.SoporteIoTVitiSense)]
    public async Task<IActionResult> Delete(int id)
    {
        var gw = await _context.Gateways.FindAsync(id);
        if (gw == null)
        {
            return NotFound(new { mensaje = $"Gateway con ID {id} no encontrado." });
        }

        _context.Gateways.Remove(gw);
        await _context.SaveChangesAsync();
        return Ok(new { mensaje = $"Gateway {gw.CodigoGateway} eliminado." });
    }

    private static string GenerarApiKey(string codigo)
    {
        var bytes = RandomNumberGenerator.GetBytes(8);
        var hex = Convert.ToHexString(bytes);
        return $"VS-{codigo.Replace("-", "")}-{hex}";
    }
}
