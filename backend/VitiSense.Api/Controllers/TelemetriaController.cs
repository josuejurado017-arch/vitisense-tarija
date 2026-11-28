using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Data;
using VitiSense.Api.DTOs;
using VitiSense.Api.Models;
using VitiSense.Api.Services;

namespace VitiSense.Api.Controllers;

/// <summary>
/// Enlace directo de hardware a produccion: recibe lecturas de nodos fisicos reenviadas por el puente
/// (firmware/bridge_render.py), suaviza la humedad de suelo, evalua riesgo de Mildiu y persiste en PostgreSQL.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[AllowAnonymous]
public class TelemetriaController : ControllerBase
{
    private const string ApiKeyHeader = "X-Gateway-ApiKey";
    private const int VentanaPromedioMovil = 5;
    private const double UmbralAlertaMildiuPct = 75.0;
    private static readonly Regex CodigoConNumero = new(@"^([A-Za-z]+)[-_ ]?(\d{1,3})$", RegexOptions.Compiled);

    private readonly VitiSenseDbContext _context;
    private readonly ILogger<TelemetriaController> _logger;

    public TelemetriaController(VitiSenseDbContext context, ILogger<TelemetriaController> logger)
    {
        _context = context;
        _logger = logger;
    }

    /// <summary>
    /// Ingesta en vivo de un nodo fisico (ej. V-01). Exige X-Gateway-ApiKey solo si la variable de entorno
    /// GATEWAY_API_KEY esta definida. Idempotente por (nodo, fecha_hora): un reenvio no duplica lecturas.
    /// </summary>
    [HttpPost("nodo-live")]
    public async Task<IActionResult> NodoLive([FromBody] NodoLiveDto? dto, [FromQuery] string? lang = "es")
    {
        bool en = string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase);
        string T(string es, string eng) => en ? eng : es;

        // 1. Validacion opcional de clave del gateway / puente
        var claveEsperada = Environment.GetEnvironmentVariable("GATEWAY_API_KEY");
        if (!string.IsNullOrWhiteSpace(claveEsperada))
        {
            var recibida = Request.Headers[ApiKeyHeader].FirstOrDefault()?.Trim() ?? string.Empty;
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(claveEsperada.Trim()), Encoding.UTF8.GetBytes(recibida)))
            {
                _logger.LogWarning("nodo-live rechazado: {Header} ausente o invalida.", ApiKeyHeader);
                return Unauthorized(new { mensaje = T($"{ApiKeyHeader} ausente o invalida.", $"Missing or invalid {ApiKeyHeader}.") });
            }
        }

        // 2. Validacion del payload
        if (dto == null)
            return BadRequest(new { mensaje = T("Cuerpo JSON vacio o invalido.", "Empty or invalid JSON body.") });
        dto.AplicarAlias();

        var codigo = NormalizarCodigoNodo(dto.NodoId);
        if (codigo == null)
            return BadRequest(new { mensaje = T("nodo_id es obligatorio (ej. \"V-01\" o 1).", "nodo_id is required (e.g. \"V-01\" or 1).") });

        if (dto.HumedadSuelo is not { } humedadCruda || humedadCruda < 0 || humedadCruda > 100)
            return BadRequest(new { mensaje = T("humedad_suelo es obligatoria y debe estar entre 0 y 100.", "humedad_suelo is required and must be between 0 and 100.") });
        if (dto.HumedadAire is not { } humAire || humAire < 0 || humAire > 100)
            return BadRequest(new { mensaje = T("humedad_aire (hum_aire) es obligatoria y debe estar entre 0 y 100.", "humedad_aire (hum_aire) is required and must be between 0 and 100.") });
        if (dto.TemperaturaAire is not { } tempAire || tempAire < -30 || tempAire > 70)
            return BadRequest(new { mensaje = T("temperatura_aire (temp_aire) es obligatoria y debe estar entre -30 y 70 C.", "temperatura_aire (temp_aire) is required and must be between -30 and 70 C.") });

        var nodo = await _context.Nodos.Include(n => n.Finca).FirstOrDefaultAsync(n => n.CodigoNodo.ToUpper() == codigo);
        if (nodo == null)
        {
            _logger.LogWarning("nodo-live descartado: nodo {Codigo} no registrado.", codigo);
            return NotFound(new { mensaje = T($"El nodo {codigo} no esta registrado. Registralo en HARDWARE / IPS.", $"Node {codigo} is not registered. Register it in HARDWARE / IPS.") });
        }

        var fechaUtc = ParsearFechaUtc(dto.FechaHora);

        // 3. Idempotencia: el puente puede reenviar la misma lectura tras un corte o reinicio
        if (await _context.Lecturas.AnyAsync(l => l.NodoId == nodo.Id && l.FechaHoraUtc == fechaUtc))
        {
            return Ok(new
            {
                mensaje = T("Lectura ya registrada; se omitio el duplicado.", "Reading already stored; duplicate skipped."),
                duplicado = true,
                nodo = nodo.CodigoNodo,
                fechaHoraUtc = fechaUtc
            });
        }

        // 4. Promedio movil de las ultimas 5 lecturas crudas de humedad de suelo (incluida la actual)
        var anteriores = await _context.Lecturas
            .Where(l => l.NodoId == nodo.Id && l.FechaHoraUtc < fechaUtc)
            .OrderByDescending(l => l.FechaHoraUtc)
            .Take(VentanaPromedioMovil - 1)
            .Select(l => new { l.HumedadSueloCrudaPct, l.HumedadSueloPct })
            .ToListAsync();

        var ventana = new List<double> { humedadCruda };
        ventana.AddRange(anteriores.Select(a => a.HumedadSueloCrudaPct ?? a.HumedadSueloPct));
        double humedadSuavizada = Math.Round(ventana.Average(), 2);

        const bool lluviaActiva = false; // El nodo no tiene pluviometro: no se asume lluvia

        // 5. Riesgo de Mildiu con la misma formula del motor IA local (USD 0.00)
        double riesgoMildiu = Math.Round(Math.Clamp(IaAgronomicaService.ScoreMildiu(tempAire, humAire, humedadSuavizada, lluviaActiva), 0.0, 95.0), 1);
        string nivel = riesgoMildiu >= UmbralAlertaMildiuPct ? "Alto" : riesgoMildiu >= 55 ? "Moderado" : "Bajo";

        byte flags = 0b00000100; // Sync OK
        if (humedadSuavizada < 35.0) flags |= 0b00000010; // Deficit hidrico

        var lectura = new LecturaTelemetria
        {
            NodoId = nodo.Id,
            FechaHoraUtc = fechaUtc,
            HumedadSueloPct = humedadSuavizada,
            HumedadSueloCrudaPct = Math.Round(humedadCruda, 2),
            SueloRawAdc = dto.SueloRaw,
            TemperaturaAmbienteC = Math.Round(tempAire, 2),
            HumedadAmbientePct = Math.Round(humAire, 2),
            // Solo datos reales del hardware: sin sonda de suelo, MQ-2, pluviometro ni bateria -> NULL
            TemperaturaSueloC = null,
            VoltajeBateria = null,
            GasHumoPpm = null,
            LluviaMm = null,
            FlagsEstado = flags,
            Origen = "Real" // Enlace live de hardware: habilita notificaciones de campo (Telegram) solo con datos reales
        };
        await _context.Lecturas.AddAsync(lectura);

        // 6. Alertas agronomicas deduplicadas por MensajeIdUnico
        var alertas = new List<AlertaPerimetral>();
        if (riesgoMildiu >= UmbralAlertaMildiuPct)
        {
            var msgId = $"MILDIU-{nodo.CodigoNodo}-{fechaUtc:yyyyMMddHH}";
            if (!await _context.Alertas.AnyAsync(a => a.MensajeIdUnico == msgId))
                alertas.Add(new AlertaPerimetral { NodoOrigenId = nodo.Id, TipoAlerta = "RiesgoMildiu", ValorDetectado = riesgoMildiu, MensajeIdUnico = msgId, FechaHoraUtc = DateTime.UtcNow, Origen = "Real" });
        }
        // Indices con los sensores reales (aire + suelo): Oidio, Botrytis, helada y golpe de calor
        async Task AlertaHoraria(string tipo, string prefijo, double valor)
        {
            var id = $"{prefijo}-{nodo.CodigoNodo}-{fechaUtc:yyyyMMddHH}";
            if (alertas.All(a => a.MensajeIdUnico != id) && !await _context.Alertas.AnyAsync(a => a.MensajeIdUnico == id))
                alertas.Add(new AlertaPerimetral { NodoOrigenId = nodo.Id, TipoAlerta = tipo, ValorDetectado = valor, MensajeIdUnico = id, FechaHoraUtc = DateTime.UtcNow, Origen = "Real" });
        }
        double riesgoOidio = AgroRiesgos.Oidio(tempAire, humAire);
        double riesgoBotrytis = AgroRiesgos.Botrytis(tempAire, humAire, humedadSuavizada);
        if (riesgoOidio >= AgroRiesgos.UmbralAltoPct) await AlertaHoraria("RiesgoOidio", "OIDIO", riesgoOidio);
        if (riesgoBotrytis >= AgroRiesgos.UmbralAltoPct) await AlertaHoraria("RiesgoBotrytis", "BOTRYTIS", riesgoBotrytis);
        if (tempAire <= AgroRiesgos.TempHeladaC) await AlertaHoraria("RiesgoHelada", "HELADA", tempAire);
        if (tempAire >= AgroRiesgos.TempCalorC) await AlertaHoraria("EstresTermico", "CALOR", tempAire);

        if (humedadSuavizada > 0 && humedadSuavizada < 25.0)
        {
            var msgId = $"HIDRICO-{nodo.CodigoNodo}-{fechaUtc:yyyyMMdd}";
            if (!await _context.Alertas.AnyAsync(a => a.MensajeIdUnico == msgId))
                alertas.Add(new AlertaPerimetral { NodoOrigenId = nodo.Id, TipoAlerta = "EstresHidricoSevero", ValorDetectado = humedadSuavizada, MensajeIdUnico = msgId, FechaHoraUtc = DateTime.UtcNow, Origen = "Real" });
        }
        if (alertas.Count > 0) await _context.Alertas.AddRangeAsync(alertas);

        // 7. Estado vivo del nodo y del gateway de su finca (no se reactiva un nodo en mantenimiento)
        string? aviso = null;
        if (nodo.Estado is "EnMantenimiento" or "Reemplazado")
            aviso = T($"El nodo {nodo.CodigoNodo} esta en estado {nodo.Estado}: la lectura se guardo pero no aporta al mapa ni a la IA.",
                      $"Node {nodo.CodigoNodo} is {nodo.Estado}: the reading was stored but does not feed the map or the AI.");
        else if (nodo.Estado != "AlertaIncendio")
            nodo.Estado = "Activo";

        var codigoGw = nodo.Finca?.GatewayAsignado;
        if (!string.IsNullOrWhiteSpace(codigoGw))
        {
            var gw = await _context.Gateways.FirstOrDefaultAsync(g => g.CodigoGateway == codigoGw);
            if (gw != null)
            {
                gw.UltimaConexionUtc = DateTime.UtcNow;
                gw.Estado = "EnLinea";
            }
        }

        await _context.SaveChangesAsync();

        // Control interno: cada lectura real puede confirmar un riego pendiente de su cuartel
        int riegosResueltos = 0;
        if (nodo.ParcelaId.HasValue)
        {
            riegosResueltos = await VerificacionRiegoService.EvaluarPendientesAsync(_context, nodo.ParcelaId.Value);
            if (riegosResueltos > 0) await _context.SaveChangesAsync();
        }

        if (!string.IsNullOrWhiteSpace(dto.Finca) && nodo.Finca != null &&
            !nodo.Finca.Nombre.Contains(dto.Finca.Trim(), StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(nodo.Finca.Codigo, dto.Finca.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("nodo-live: finca declarada '{Declarada}' no coincide con la registrada '{Registrada}' para {Nodo}.", dto.Finca, nodo.Finca.Nombre, nodo.CodigoNodo);
        }

        return StatusCode(201, new
        {
            mensaje = T("Lectura en vivo registrada.", "Live reading stored."),
            duplicado = false,
            nodo = nodo.CodigoNodo,
            finca = nodo.Finca?.Nombre,
            fechaHoraUtc = fechaUtc,
            humedadSueloCrudaPct = lectura.HumedadSueloCrudaPct,
            humedadSueloSuavizadaPct = humedadSuavizada,
            lecturasEnPromedio = ventana.Count,
            riesgoMildiuPct = riesgoMildiu,
            riesgoOidioPct = riesgoOidio,
            riesgoBotrytisPct = riesgoBotrytis,
            nivelRiesgoMildiu = en ? nivel switch { "Alto" => "High", "Moderado" => "Moderate", _ => "Low" } : nivel,
            alertasDisparadas = alertas.Select(a => a.TipoAlerta),
            riegosVerificados = riegosResueltos,
            aviso
        });
    }

    /// <summary>
    /// Historial productivo por cuartel (Problematica P2): resume los ultimos dias de lecturas medidas
    /// (ventanas de 20 min), riesgos agronomicos acumulados, grados-dia y el control de riegos con sensor.
    /// No expone costos en Bs.
    /// </summary>
    [HttpGet("historial-cuarteles")]
    [Authorize]
    public async Task<IActionResult> HistorialCuarteles([FromQuery] int? fincaId = null, [FromQuery] int dias = 7)
    {
        dias = Math.Clamp(dias, 1, 30);
        var desde = DateTime.UtcNow.AddDays(-dias);
        var parcelas = await _context.Parcelas.AsNoTracking()
            .Where(p => !fincaId.HasValue || p.FincaId == fincaId.Value)
            .OrderBy(p => p.Id).ToListAsync();
        var idsParcelas = parcelas.Select(p => p.Id).ToHashSet();
        var nodos = await _context.Nodos.AsNoTracking()
            .Where(n => n.NivelCascada > 0 && n.ParcelaId != null && idsParcelas.Contains(n.ParcelaId.Value)
                        && n.Estado != "EnMantenimiento" && n.Estado != "Reemplazado")
            .ToListAsync();
        var reales = await VerificacionRiegoService.NodosRealesAsync(_context, nodos.Select(n => n.Id));
        var ventanas = await IaAgronomicaService.CargarVentanasAsync(_context, nodos.Select(n => n.Id).ToHashSet(), TimeSpan.FromDays(dias));
        ventanas = ventanas.Where(v => v.FechaHoraUtc >= desde).ToList();
        var labores = await _context.Labores.AsNoTracking()
            .Include(l => l.Insumo)
            .Where(l => idsParcelas.Contains(l.ParcelaId) && l.FechaUtc >= desde)
            .ToListAsync();
        var lotes = await _context.Lotes.AsNoTracking().Where(l => idsParcelas.Contains(l.ParcelaId)).ToListAsync();
        var paso = TimeSpan.FromMinutes(20);

        var resultado = parcelas.Select(p =>
        {
            var idsNodosP = nodos.Where(n => n.ParcelaId == p.Id).Select(n => n.Id).ToHashSet();
            // Una ventana por instante: promedio entre los nodos del cuartel
            var serie = ventanas.Where(v => idsNodosP.Contains(v.NodoId))
                .GroupBy(v => v.FechaHoraUtc)
                .Select(g => new VentanaCuartel(
                    g.Average(x => x.TemperaturaAmbienteC),
                    g.Average(x => x.HumedadAmbientePct),
                    g.Average(x => x.HumedadSueloPct)))
                .ToList();
            double horas = serie.Count * paso.TotalHours;
            double HorasSi(Func<VentanaCuartel, bool> cond) => Math.Round(serie.Count(cond) * paso.TotalHours, 1);
            var laboresP = labores.Where(l => l.ParcelaId == p.Id).ToList();
            var riegos = laboresP.Where(l => VerificacionRiegoService.EsRiego(l.TipoLabor)).ToList();
            var lote = lotes.FirstOrDefault(l => l.ParcelaId == p.Id);
            return new
            {
                parcelaId = p.Id,
                parcela = p.Nombre,
                variedad = p.VariedadUva,
                lote = lote?.CodigoLote,
                gradosBrix = lote?.GradosBrixActuales,
                fenologia = lote?.EstadoFenologico,
                nodosReales = idsNodosP.Count(id => reales.Contains(id)),
                horasDatos = Math.Round(horas, 1),
                humedadSueloPromPct = serie.Count > 0 ? Math.Round(serie.Average(x => x.Suelo), 1) : (double?)null,
                humedadSueloMinPct = serie.Count > 0 ? Math.Round(serie.Min(x => x.Suelo), 1) : (double?)null,
                humedadSueloMaxPct = serie.Count > 0 ? Math.Round(serie.Max(x => x.Suelo), 1) : (double?)null,
                gradosDia = Math.Round(serie.Sum(x => AgroRiesgos.GradosDia(x.Temp, paso)), 2),
                horasRiesgoMildiu = HorasSi(x => AgroRiesgos.Mildiu(x.Temp, x.HumAire, x.Suelo) >= AgroRiesgos.UmbralAltoPct),
                horasRiesgoOidio = HorasSi(x => AgroRiesgos.Oidio(x.Temp, x.HumAire) >= AgroRiesgos.UmbralAltoPct),
                horasRiesgoBotrytis = HorasSi(x => AgroRiesgos.Botrytis(x.Temp, x.HumAire, x.Suelo) >= AgroRiesgos.UmbralAltoPct),
                horasHelada = HorasSi(x => x.Temp <= AgroRiesgos.TempHeladaC),
                horasCalor = HorasSi(x => x.Temp >= AgroRiesgos.TempCalorC),
                riegos = riegos.Count,
                riegosVerificados = riegos.Count(l => l.VerificacionSensor == VerificacionRiegoService.Verificado),
                riegosNoVerificados = riegos.Count(l => l.VerificacionSensor == VerificacionRiegoService.NoVerificado),
                riegosPendientes = riegos.Count(l => l.VerificacionSensor == VerificacionRiegoService.Pendiente),
                aplicacionesFitosanitarias = laboresP.Count(l => l.TipoLabor.Contains("Fitosanitario", StringComparison.OrdinalIgnoreCase)),
                insumos = laboresP.Where(l => l.Insumo != null)
                    .GroupBy(l => new { l.Insumo!.Nombre, l.Insumo.Unidad })
                    .Select(g => new { nombre = g.Key.Nombre, unidad = g.Key.Unidad, cantidad = Math.Round(g.Sum(x => x.CantidadUsada), 2) })
                    .ToList()
            };
        }).ToList();

        return Ok(new { dias, desdeUtc = desde, cuarteles = resultado });
    }

    /// <summary>"V-01", "v01", "V_1", 1 o "1" se normalizan a "V-01"; otros codigos se respetan en mayusculas.</summary>
    private static string? NormalizarCodigoNodo(JsonElement valor)
    {
        string? texto = valor.ValueKind switch
        {
            JsonValueKind.String => valor.GetString(),
            JsonValueKind.Number => valor.TryGetInt32(out var n) ? n.ToString(CultureInfo.InvariantCulture) : null,
            _ => null
        };
        if (string.IsNullOrWhiteSpace(texto)) return null;
        texto = texto.Trim().ToUpperInvariant();

        if (int.TryParse(texto, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numero) && numero > 0)
            return $"V-{numero:00}";

        var m = CodigoConNumero.Match(texto);
        return m.Success ? $"{m.Groups[1].Value}-{int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture):00}" : texto;
    }

    /// <summary>
    /// ISO 8601 con zona se respeta; sin zona se asume hora local de Bolivia (UTC-4, configurable con
    /// TELEMETRIA_UTC_OFFSET_HORAS). Fechas ausentes, invalidas o adelantadas mas de 5 min usan la hora del servidor.
    /// </summary>
    private static DateTime ParsearFechaUtc(string? texto)
    {
        var ahora = DateTime.UtcNow;
        if (string.IsNullOrWhiteSpace(texto)) return ahora;

        DateTime utc;
        if (DateTimeOffset.TryParse(texto, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto) &&
            (texto.EndsWith('Z') || Regex.IsMatch(texto, @"[+-]\d{2}:?\d{2}$")))
        {
            utc = dto.UtcDateTime;
        }
        else if (DateTime.TryParse(texto, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            var offsetHoras = double.TryParse(Environment.GetEnvironmentVariable("TELEMETRIA_UTC_OFFSET_HORAS"),
                NumberStyles.Float, CultureInfo.InvariantCulture, out var h) ? h : -4.0;
            utc = DateTime.SpecifyKind(local.AddHours(-offsetHoras), DateTimeKind.Utc);
        }
        else
        {
            return ahora;
        }

        return utc > ahora.AddMinutes(5) ? ahora : utc;
    }

    /// <summary>Promedio de los nodos de un cuartel en una ventana de 20 min.</summary>
    private readonly record struct VentanaCuartel(double Temp, double HumAire, double Suelo);
}
