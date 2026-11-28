using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;
using System.Text;
using VitiSense.Api.Campo;
using VitiSense.Api.Data;
using VitiSense.Api.DTOs;
using VitiSense.Api.Models;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[AllowAnonymous]
public class GatewayController : ControllerBase
{
    private readonly VitiSenseDbContext _context;
    private readonly ILogger<GatewayController> _logger;
    private readonly DispositivosOptions _dispositivos;

    public GatewayController(VitiSenseDbContext context, ILogger<GatewayController> logger, IOptions<DispositivosOptions> dispositivos)
    {
        _context = context;
        _logger = logger;
        _dispositivos = dispositivos.Value;
    }

    private const string ApiKeyHeader = "X-Gateway-ApiKey";

    /// <summary>
    /// Validacion opcional y consistente de X-Gateway-ApiKey para todos los endpoints de ingesta.
    /// - Sin cabecera: se permite (compatibilidad con pruebas locales / simulador). Retorna (null, null).
    /// - Con cabecera y gatewayId declarado: el gateway debe estar registrado y su ApiKey coincidir.
    /// - Con cabecera sin gatewayId (alerta-flooding): la ApiKey debe pertenecer a un gateway registrado.
    /// La comparacion usa tiempo constante para no filtrar informacion por timing.
    /// </summary>
    private async Task<(GatewayDispositivo? gateway, IActionResult? error)> ValidarApiKeyOpcionalAsync(string? gatewayIdDeclarado)
    {
        var apiKey = Request.Headers[ApiKeyHeader].FirstOrDefault()?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            if (_dispositivos.ExigirApiKey)
                return (null, Unauthorized(new { mensaje = "Se requiere la clave del gateway para enviar mediciones reales." }));
            return (null, null);
        }

        var gateways = await _context.Gateways.ToListAsync();
        GatewayDispositivo? gw;

        if (!string.IsNullOrWhiteSpace(gatewayIdDeclarado))
        {
            var codigo = gatewayIdDeclarado.Trim().ToUpperInvariant();
            gw = gateways.FirstOrDefault(g => g.CodigoGateway.ToUpperInvariant() == codigo);
            if (gw == null)
            {
                _logger.LogWarning("Ingesta rechazada: gateway {Gateway} no registrado.", codigo);
                return (null, Unauthorized(new { mensaje = $"El gateway {codigo} no esta registrado en GatewaysDispositivos." }));
            }
            if (!ApiKeyCoincide(gw.ApiKey, apiKey))
            {
                _logger.LogWarning("Ingesta rechazada: {Header} invalida para {Gateway}.", ApiKeyHeader, codigo);
                return (null, Unauthorized(new { mensaje = $"{ApiKeyHeader} invalida para el gateway {gw.CodigoGateway}." }));
            }
            return (gw, null);
        }

        gw = gateways.FirstOrDefault(g => ApiKeyCoincide(g.ApiKey, apiKey));
        if (gw == null)
        {
            _logger.LogWarning("Ingesta rechazada: {Header} no pertenece a ningun gateway registrado.", ApiKeyHeader);
            return (null, Unauthorized(new { mensaje = $"{ApiKeyHeader} no corresponde a ningun gateway registrado." }));
        }
        return (gw, null);
    }

    private static bool ApiKeyCoincide(string? esperada, string recibida)
    {
        if (string.IsNullOrEmpty(esperada)) return false;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(esperada),
            Encoding.UTF8.GetBytes(recibida));
    }

    /// <summary>
    /// Un gateway autenticado solo puede informar nodos de su propio arbol mesh.
    /// Se recorre NodoPadreId hasta la raiz (NivelCascada 0 = gateway).
    /// </summary>
    private static bool NodoPertenece(GatewayDispositivo? gw, NodoCampo nodo, Dictionary<int, NodoCampo> nodosById)
    {
        if (gw == null) return true; // Solo modo local de demostracion sin clave.
        var actual = nodo;
        var visitados = new HashSet<int>();
        while (actual.NodoPadreId.HasValue && visitados.Add(actual.Id))
        {
            if (!nodosById.TryGetValue(actual.NodoPadreId.Value, out var padre)) return false;
            actual = padre;
        }
        return string.Equals(actual.CodigoNodo, gw.CodigoGateway, StringComparison.OrdinalIgnoreCase);
    }

    private static string OrigenLectura(GatewayDispositivo? gw) => gw != null ? "Real" : "Desconocida";

    /// <summary>
    /// Log de los últimos paquetes recibidos por el Gateway (lecturas más recientes con código de nodo).
    /// </summary>
    [HttpGet("log-paquetes")]
    public async Task<IActionResult> LogPaquetes([FromQuery] int limite = 40, [FromQuery] int? fincaId = null)
    {
        var query = _context.Lecturas.AsNoTracking().AsQueryable();
        if (fincaId.HasValue && fincaId.Value > 0)
        {
            query = query.Where(l => l.Nodo != null && l.Nodo.FincaId == fincaId.Value);
        }

        var log = await query
            .OrderByDescending(l => l.FechaHoraUtc)
            .ThenByDescending(l => l.Id)
            .Take(Math.Clamp(limite, 1, 200))
            .Select(l => new
            {
                l.Id,
                CodigoNodo = l.Nodo != null ? l.Nodo.CodigoNodo : "",
                NivelCascada = l.Nodo != null ? l.Nodo.NivelCascada : 0,
                l.FechaHoraUtc,
                l.TemperaturaSueloC,
                l.HumedadSueloPct,
                l.TemperaturaAmbienteC,
                l.HumedadAmbientePct,
                l.HumedadSueloCrudaPct,
                l.SueloRawAdc,
                l.GasHumoPpm,
                l.LluviaMm,
                l.VoltajeBateria,
                l.FlagsEstado
            })
            .ToListAsync();

        return Ok(log);
    }

    /// <summary>
    /// Recibe el JSON desempaquetado de la trama binaria de múltiples nodos hijos agregados en un slot ESP-NOW.
    /// </summary>
    [HttpPost("ingesta-paquete")]
    public async Task<IActionResult> IngestaPaquete([FromBody] IngestaPaqueteDto paquete)
    {
        if (paquete == null || paquete.Tramas == null || paquete.Tramas.Count == 0)
        {
            return BadRequest(new { mensaje = "El paquete de telemetría no contiene tramas válidas." });
        }

        var (gwAutenticado, errorApiKey) = await ValidarApiKeyOpcionalAsync(paquete.GatewayId);
        if (errorApiKey != null) return errorApiKey;

        var nodos = await _context.Nodos.ToListAsync();
        var nodoMap = nodos.ToDictionary(n => n.CodigoNodo.ToUpperInvariant(), n => n);
        var nodosById = nodos.ToDictionary(n => n.Id, n => n);

        var lecturasNuevas = new List<LecturaTelemetria>();
        var alertasNuevas = new List<AlertaPerimetral>();

        foreach (var trama in paquete.Tramas)
        {
            var codigo = trama.CodigoNodo.Trim().ToUpperInvariant();
            if (!nodoMap.TryGetValue(codigo, out var nodo))
            {
                _logger.LogWarning("Trama descartada para nodo no registrado: {Codigo}", trama.CodigoNodo);
                continue;
            }
            if (!NodoPertenece(gwAutenticado, nodo, nodosById))
            {
                _logger.LogWarning("Trama descartada: nodo {Codigo} no pertenece al gateway autenticado.", codigo);
                continue;
            }

            // Actualizar estado del nodo con la trama viva
            nodo.PorcentajeBateria = Math.Clamp(trama.PorcentajeBateria, 0, 100);
            nodo.RssiDbm = trama.RssiDbm;
            nodo.Estado = "Activo";

            var lectura = new LecturaTelemetria
            {
                NodoId = nodo.Id,
                FechaHoraUtc = paquete.TimestampUtc != default ? paquete.TimestampUtc : DateTime.UtcNow,
                TemperaturaSueloC = trama.TemperaturaSueloC,
                HumedadSueloPct = trama.HumedadSueloPct,
                TemperaturaAmbienteC = trama.TemperaturaAmbienteC,
                HumedadAmbientePct = trama.HumedadAmbientePct,
                GasHumoPpm = trama.GasHumoPpm,
                LluviaMm = Math.Max(0.0, Math.Round(trama.LluviaMm, 2)),
                VoltajeBateria = trama.VoltajeBateria,
                FlagsEstado = trama.FlagsEstado,
                Origen = OrigenLectura(gwAutenticado)
            };
            lecturasNuevas.Add(lectura);

            // Reglas de alerta perimetral / agronómica:
            // 1. Alerta de Batería Crítica
            if (nodo.PorcentajeBateria <= 15)
            {
                var msgId = $"BAT-{nodo.CodigoNodo}-{DateTime.UtcNow:yyyyMMddHH}";
                if (!await _context.Alertas.AnyAsync(a => a.MensajeIdUnico == msgId))
                {
                    alertasNuevas.Add(new AlertaPerimetral
                    {
                        NodoOrigenId = nodo.Id,
                        TipoAlerta = "BateriaCritica",
                        ValorDetectado = nodo.PorcentajeBateria,
                        MensajeIdUnico = msgId,
                        FechaHoraUtc = DateTime.UtcNow,
                        Origen = OrigenLectura(gwAutenticado)
                    });
                }
            }

            // 2. Alerta de Humo MQ-2
            if (nodo.TieneSensorHumoMq2 && trama.GasHumoPpm >= 120.0)
            {
                nodo.Estado = "AlertaIncendio";
                var msgId = $"MQ2-{nodo.CodigoNodo}-{DateTime.UtcNow:yyyyMMddHHmm}";
                if (!await _context.Alertas.AnyAsync(a => a.MensajeIdUnico == msgId))
                {
                    alertasNuevas.Add(new AlertaPerimetral
                    {
                        NodoOrigenId = nodo.Id,
                        TipoAlerta = "IncendioFlooding",
                        ValorDetectado = trama.GasHumoPpm,
                        MensajeIdUnico = msgId,
                        FechaHoraUtc = DateTime.UtcNow,
                        Origen = OrigenLectura(gwAutenticado)
                    });
                }
            }

            // 3. Estrés hídrico severo
            if (trama.HumedadSueloPct > 0 && trama.HumedadSueloPct < 25.0)
            {
                var msgId = $"HIDRICO-{nodo.CodigoNodo}-{DateTime.UtcNow:yyyyMMdd}";
                if (!await _context.Alertas.AnyAsync(a => a.MensajeIdUnico == msgId))
                {
                    alertasNuevas.Add(new AlertaPerimetral
                    {
                        NodoOrigenId = nodo.Id,
                        TipoAlerta = "EstresHidricoSevero",
                        ValorDetectado = trama.HumedadSueloPct,
                        MensajeIdUnico = msgId,
                        FechaHoraUtc = DateTime.UtcNow,
                        Origen = OrigenLectura(gwAutenticado)
                    });
                }
            }
        }

        if (lecturasNuevas.Count > 0)
        {
            await _context.Lecturas.AddRangeAsync(lecturasNuevas);
        }

        if (alertasNuevas.Count > 0)
        {
            await _context.Alertas.AddRangeAsync(alertasNuevas);
        }

        await _context.SaveChangesAsync();

        // Actualizar marca de conexion del Gateway fisico registrado si existe
        var gwReg = gwAutenticado
            ?? await _context.Gateways.FirstOrDefaultAsync(g => g.CodigoGateway.ToUpper() == paquete.GatewayId.Trim().ToUpper());
        if (gwReg != null)
        {
            gwReg.UltimaConexionUtc = DateTime.UtcNow;
            gwReg.Estado = "EnLinea";
            await _context.SaveChangesAsync();
        }

        return Ok(new
        {
            mensaje = "Paquete procesado correctamente por el Gateway.",
            gatewayId = paquete.GatewayId,
            slotId = paquete.SlotId,
            tramasProcesadas = lecturasNuevas.Count,
            alertasDisparadas = alertasNuevas.Count,
            alertas = alertasNuevas.Select(a => new { a.TipoAlerta, a.ValorDetectado, a.MensajeIdUnico })
        });
    }

    /// <summary>
    /// Soporte Offline / Buffer Edge (Bonus Rubrica):
    /// Recibe lotes historicos almacenados en memoria flash/SD del Gateway cuando vuelve internet en zona rural.
    /// Ordena cronologicamente por timestamp original de captura y deduplica lecturas repetidas.
    /// </summary>
    [HttpPost("ingesta-lote-offline")]
    public async Task<IActionResult> IngestaLoteOffline([FromBody] IngestaLoteOfflineDto lote)
    {
        if (lote == null || lote.Paquetes == null || lote.Paquetes.Count == 0)
        {
            return BadRequest(new { mensaje = "El lote offline no contiene paquetes buffered." });
        }

        // Validacion opcional de X-Gateway-ApiKey (misma regla que ingesta-paquete y alerta-flooding)
        var (gwAutenticado, errorApiKey) = await ValidarApiKeyOpcionalAsync(lote.GatewayId);
        if (errorApiKey != null) return errorApiKey;

        var gw = gwAutenticado ?? await _context.Gateways
            .FirstOrDefaultAsync(g => g.CodigoGateway.ToUpper() == lote.GatewayId.Trim().ToUpper());

        var nodos = await _context.Nodos.ToListAsync();
        var nodoMap = nodos.ToDictionary(n => n.CodigoNodo.ToUpperInvariant(), n => n);
        var nodosById = nodos.ToDictionary(n => n.Id, n => n);

        // Ordenar cronologicamente todos los paquetes por timestamp original de captura en campo
        var paquetesOrdenados = lote.Paquetes
            .OrderBy(p => p.TimestampUtc)
            .ToList();

        var lecturasNuevas = new List<LecturaTelemetria>();
        int duplicadasOmitidas = 0;
        DateTime? masAntigua = null;
        DateTime? masReciente = null;

        foreach (var pkt in paquetesOrdenados)
        {
            var ts = pkt.TimestampUtc == default ? DateTime.UtcNow : DateTime.SpecifyKind(pkt.TimestampUtc, DateTimeKind.Utc);
            if (masAntigua == null || ts < masAntigua) masAntigua = ts;
            if (masReciente == null || ts > masReciente) masReciente = ts;

            foreach (var trama in pkt.Tramas)
            {
                var codigo = trama.CodigoNodo.Trim().ToUpperInvariant();
                if (!nodoMap.TryGetValue(codigo, out var nodo)) continue;
                if (!NodoPertenece(gwAutenticado, nodo, nodosById))
                {
                    duplicadasOmitidas++;
                    continue;
                }

                // Evitar duplicacion si el Gateway reenvia el mismo archivo SD tras corte de luz
                var yaExiste = await _context.Lecturas.AnyAsync(l => l.NodoId == nodo.Id && l.FechaHoraUtc == ts);
                if (yaExiste)
                {
                    duplicadasOmitidas++;
                    continue;
                }

                lecturasNuevas.Add(new LecturaTelemetria
                {
                    NodoId = nodo.Id,
                    FechaHoraUtc = ts,
                    TemperaturaSueloC = trama.TemperaturaSueloC,
                    HumedadSueloPct = trama.HumedadSueloPct,
                    TemperaturaAmbienteC = trama.TemperaturaAmbienteC,
                    HumedadAmbientePct = trama.HumedadAmbientePct,
                    GasHumoPpm = trama.GasHumoPpm,
                    LluviaMm = Math.Max(0.0, Math.Round(trama.LluviaMm, 2)),
                    VoltajeBateria = trama.VoltajeBateria,
                    FlagsEstado = trama.FlagsEstado,
                    Origen = OrigenLectura(gw)
                });

                // Actualizar telemetria del nodo con el paquete mas reciente del lote
                nodo.PorcentajeBateria = Math.Clamp(trama.PorcentajeBateria, 0, 100);
                nodo.RssiDbm = trama.RssiDbm;
                if (nodo.Estado != "AlertaIncendio" && nodo.Estado != "EnMantenimiento")
                {
                    nodo.Estado = "Activo";
                }
            }
        }

        if (lecturasNuevas.Count > 0)
        {
            await _context.Lecturas.AddRangeAsync(lecturasNuevas);
        }

        if (gw != null)
        {
            gw.UltimaConexionUtc = DateTime.UtcNow;
            gw.Estado = "EnLinea";
        }

        await _context.SaveChangesAsync();

        return Ok(new
        {
            mensaje = $"Sincronizacion de buffer offline completada para {lote.GatewayId}.",
            gatewayId = lote.GatewayId,
            origenMemoria = lote.OrigenMemoria,
            paquetesRecibidos = paquetesOrdenados.Count,
            lecturasIngestadas = lecturasNuevas.Count,
            duplicadasOmitidas,
            ventanaOriginalDesdeUtc = masAntigua,
            ventanaOriginalHastaUtc = masReciente,
            estadoGatewayActual = gw?.Estado ?? "EnLinea"
        });
    }

    /// <summary>
    /// Endpoint prioritario fuera de ciclo (flooding out-of-cycle) para alertas críticas inmediatas de MQ-2.
    /// Valida MensajeIdUnico para deduplicar ráfagas de retransmisión.
    /// </summary>
    [HttpPost("alerta-flooding")]
    public async Task<IActionResult> AlertaFlooding([FromBody] AlertaFloodingDto alertaDto)
    {
        if (string.IsNullOrWhiteSpace(alertaDto.MensajeIdUnico))
        {
            return BadRequest(new { mensaje = "El campo MensajeIdUnico es obligatorio para deduplicar flooding." });
        }

        // La autenticacion va antes de la deduplicacion para no revelar MensajeIds a emisores no autorizados
        var (gwAutenticado, errorApiKey) = await ValidarApiKeyOpcionalAsync(null);
        if (errorApiKey != null) return errorApiKey;

        // Deduplicación en O(1) vía índice único
        var existe = await _context.Alertas.AnyAsync(a => a.MensajeIdUnico == alertaDto.MensajeIdUnico);
        if (existe)
        {
            _logger.LogInformation("Mensaje flooding deduplicado (ignorado): {MsgId}", alertaDto.MensajeIdUnico);
            return Ok(new
            {
                deduplicado = true,
                mensaje = "Alerta flooding ya registrada previamente. Ráfaga ignorada con éxito.",
                mensajeIdUnico = alertaDto.MensajeIdUnico
            });
        }

        var nodo = await _context.Nodos.FirstOrDefaultAsync(n => n.CodigoNodo.ToUpper() == alertaDto.CodigoNodo.Trim().ToUpper());
        if (nodo == null)
        {
            return NotFound(new { mensaje = $"Nodo {alertaDto.CodigoNodo} no encontrado." });
        }

        nodo.Estado = "AlertaIncendio";

        var alerta = new AlertaPerimetral
        {
            NodoOrigenId = nodo.Id,
            FechaHoraUtc = alertaDto.FechaHoraUtc ?? DateTime.UtcNow,
            TipoAlerta = string.IsNullOrWhiteSpace(alertaDto.TipoAlerta) ? "IncendioFlooding" : alertaDto.TipoAlerta,
            ValorDetectado = alertaDto.ValorDetectado,
            MensajeIdUnico = alertaDto.MensajeIdUnico,
            Atendida = false,
            Origen = OrigenLectura(gwAutenticado)
        };

        await _context.Alertas.AddAsync(alerta);

        // Guardar lectura inmediata de telemetría fuera de ciclo
        var lecturaInmediata = new LecturaTelemetria
        {
            NodoId = nodo.Id,
            FechaHoraUtc = alerta.FechaHoraUtc,
            TemperaturaAmbienteC = alertaDto.TemperaturaAmbienteC ?? 45.0,
            GasHumoPpm = alertaDto.GasHumoPpm ?? alertaDto.ValorDetectado,
            TemperaturaSueloC = 22.0,
            HumedadSueloPct = 30.0,
            HumedadAmbientePct = 20.0,
            VoltajeBateria = 3.8,
            FlagsEstado = 0b00001000, // Flag de alerta MQ-2
            Origen = OrigenLectura(gwAutenticado)
        };
        await _context.Lecturas.AddAsync(lecturaInmediata);

        if (gwAutenticado != null)
        {
            gwAutenticado.UltimaConexionUtc = DateTime.UtcNow;
            gwAutenticado.Estado = "EnLinea";
        }

        await _context.SaveChangesAsync();

        return StatusCode(201, new
        {
            deduplicado = false,
            mensaje = "¡ALERTA PERIMETRAL DISPARADA! Estado de nodo actualizado a AlertaIncendio.",
            alertaId = alerta.Id,
            nodo = nodo.CodigoNodo,
            tipo = alerta.TipoAlerta,
            valor = alerta.ValorDetectado,
            mensajeIdUnico = alerta.MensajeIdUnico,
            fechaHoraUtc = alerta.FechaHoraUtc
        });
    }
}
