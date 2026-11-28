using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VitiSense.Api.Campo;
using VitiSense.Api.Data;
using VitiSense.Api.DTOs;
using VitiSense.Api.Models;
using VitiSense.Api.Services;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = RolesUsuario.SoporteIoTVitiSense)]
public class SimuladorController : ControllerBase
{
    private readonly VitiSenseDbContext _context;
    private readonly ILogger<SimuladorController> _logger;
    private readonly ModoDemoOptions _modoDemo;
    private static readonly Random _rnd = new();

    public SimuladorController(VitiSenseDbContext context, ILogger<SimuladorController> logger, IOptions<ModoDemoOptions> modoDemo)
    {
        _context = context;
        _logger = logger;
        _modoDemo = modoDemo.Value;
    }

    private void EnsureDemo()
    {
        if (!_modoDemo.Habilitado) throw new CampoException("La simulacion esta desactivada. No se generan mediciones falsas sin un modo de demostracion autorizado.", 403);
    }

    /// <summary>
    /// Simula una ventana completa de sincronización en cascada ESP-NOW:
    /// Slot 1 (Nivel 3/4) -> Slot 2 (Nivel 2) -> Slot 3 (Nivel 1) -> Slot 4 (Gateway GW-01).
    /// </summary>
    [HttpPost("ejecutar-ciclo")]
    public async Task<IActionResult> EjecutarCiclo([FromQuery] int? fincaId = null)
    {
        EnsureDemo();
        var queryNodos = _context.Nodos.Where(n => n.NivelCascada > 0 && n.Estado != "EnMantenimiento" && n.Estado != "Reemplazado");
        if (fincaId.HasValue && fincaId.Value > 0)
        {
            queryNodos = queryNodos.Where(n => n.FincaId == fincaId.Value);
        }
        var nodos = await queryNodos.ToListAsync();
        // Los nodos con hardware real nunca reciben lecturas simuladas
        var idsReales = await VerificacionRiegoService.NodosRealesAsync(_context, nodos.Select(n => n.Id));
        nodos = nodos.Where(n => !idsReales.Contains(n.Id)).ToList();
        if (nodos.Count == 0)
        {
            return BadRequest(new { mensaje = idsReales.Count > 0
                ? "Todos los nodos operativos de esta finca envian datos reales del hardware: la simulacion no aplica."
                : "No hay nodos registrados en la red." });
        }

        var ahora = DateTime.UtcNow;
        var tramas = new List<TramaNodoDto>();

        var ultimasPorNodo = await _context.Lecturas
            .GroupBy(l => l.NodoId)
            .Select(g => g.OrderByDescending(l => l.FechaHoraUtc).FirstOrDefault()!)
            .ToDictionaryAsync(l => l.NodoId);

        // Simular lecturas ambientales para el Valle Central de Tarija (Tolomosa / Uriondo)
        // Evolucionando con realismo sobre la humedad actual de cada sector
        foreach (var nodo in nodos)
        {
            var deltaBateria = _rnd.Next(-1, 2);
            nodo.PorcentajeBateria = Math.Clamp(nodo.PorcentajeBateria + deltaBateria, 20, 100);
            nodo.RssiDbm = -65 - (nodo.NivelCascada * 5) + _rnd.Next(-3, 4);

            if (nodo.Estado != "AlertaIncendio")
            {
                nodo.Estado = "Activo";
            }

            ultimasPorNodo.TryGetValue(nodo.Id, out var prev);
            double baseHum = prev?.HumedadSueloPct ?? 40.0;
            double baseTempSuelo = prev?.TemperaturaSueloC ?? 20.0;

            // Ligera evapotranspiración (-0.3%) + variación de sensor ADC
            double nuevaHum = Math.Clamp(Math.Round(baseHum - 0.25 + (_rnd.NextDouble() - 0.45) * 1.1, 2), 21.0, 58.0);
            double nuevaTempSuelo = Math.Clamp(Math.Round(baseTempSuelo + (_rnd.NextDouble() - 0.48) * 0.6, 2), 14.0, 31.0);

            byte flags = 0b00000100; // Sync OK
            if (nuevaHum < 35.0) flags |= 0b00000010; // Déficit hídrico
            if (nodo.PorcentajeBateria < 40) flags |= 0b00000001; // Batería baja

            var lectura = new TramaNodoDto
            {
                CodigoNodo = nodo.CodigoNodo,
                TemperaturaSueloC = nuevaTempSuelo,
                HumedadSueloPct = nuevaHum,
                TemperaturaAmbienteC = Math.Round(22.5 + (_rnd.NextDouble() * 4.5), 2),
                HumedadAmbientePct = Math.Round(38.0 + (_rnd.NextDouble() * 12.0), 2),
                GasHumoPpm = nodo.TieneSensorHumoMq2 ? Math.Round(12.0 + (_rnd.NextDouble() * 14.0), 2) : 0.0,
                LluviaMm = 0.0,
                VoltajeBateria = Math.Round(3.50 + ((nodo.PorcentajeBateria / 100.0) * 0.68), 2),
                PorcentajeBateria = nodo.PorcentajeBateria,
                RssiDbm = nodo.RssiDbm,
                FlagsEstado = flags
            };
            tramas.Add(lectura);
        }

        // Ingestar a través de la lógica de procesamiento
        var paquete = new IngestaPaqueteDto
        {
            GatewayId = "GW-01",
            SlotId = 4,
            TimestampUtc = ahora,
            Tramas = tramas
        };

        var lecturasEntidades = tramas.Select(t =>
        {
            var nodo = nodos.First(n => n.CodigoNodo == t.CodigoNodo);
            return new LecturaTelemetria
            {
                NodoId = nodo.Id,
                FechaHoraUtc = ahora,
                TemperaturaSueloC = t.TemperaturaSueloC,
                HumedadSueloPct = t.HumedadSueloPct,
                TemperaturaAmbienteC = t.TemperaturaAmbienteC,
                HumedadAmbientePct = t.HumedadAmbientePct,
                GasHumoPpm = t.GasHumoPpm,
                LluviaMm = t.LluviaMm,
                VoltajeBateria = t.VoltajeBateria,
                FlagsEstado = t.FlagsEstado,
                Origen = "Simulada"
            };
        }).ToList();

        await _context.Lecturas.AddRangeAsync(lecturasEntidades);
        await _context.SaveChangesAsync();

        return Ok(new
        {
            mensaje = "Ciclo de cascada ESP-NOW ejecutado exitosamente.",
            ventanaSincronizacion = new
            {
                slot1_Nivel3 = "Transmisión de nodos periféricos (V-09, V-10, V-11, V-12) a nodos de Nivel 2.",
                slot2_Nivel2 = "Agregación de tramas por nodos Nivel 2 (V-05, V-06, V-07, V-08) y forward a Nivel 1.",
                slot3_Nivel1 = "Consolidación de paquetes en Nivel 1 (V-01, V-02, V-03, V-04) y envío a GW-01.",
                slot4_Gateway = "GW-01 recibe 12 tramas agregadas (~144 bytes totales) e ingesta a Supabase/PostgreSQL."
            },
            timestampUtc = ahora,
            nodosTransmitidos = tramas.Count,
            lecturas = tramas
        });
    }

    /// <summary>
    /// Simula una alerta inmediata de incendio en uno de los nodos perimetrales con sensor MQ-2 (V-10, V-11 o V-12).
    /// </summary>
    [HttpPost("disparar-incendio-perimetro")]
    public async Task<IActionResult> DispararIncendioPerimetro([FromQuery] string? codigoNodo = null)
    {
        EnsureDemo();
        var targetCode = string.IsNullOrWhiteSpace(codigoNodo) ? "V-10" : codigoNodo.Trim().ToUpperInvariant();

        var nodo = await _context.Nodos.FirstOrDefaultAsync(n => n.CodigoNodo.ToUpper() == targetCode);
        if (nodo == null)
        {
            nodo = await _context.Nodos.FirstOrDefaultAsync(n => n.TieneSensorHumoMq2)
                   ?? await _context.Nodos.FirstAsync();
        }

        if ((await VerificacionRiegoService.NodosRealesAsync(_context, new[] { nodo.Id })).Count > 0)
        {
            return Conflict(new { mensaje = $"{nodo.CodigoNodo} envia datos reales del hardware y no tiene sensor MQ-2: no se simula un incendio sobre el." });
        }

        nodo.Estado = "AlertaIncendio";

        var gasSpike = Math.Round(450.0 + (_rnd.NextDouble() * 320.0), 2);
        var tempSpike = Math.Round(42.0 + (_rnd.NextDouble() * 12.0), 2);
        var msgId = $"INCENDIO-{nodo.CodigoNodo}-{DateTime.UtcNow.Ticks}";

        var alerta = new AlertaPerimetral
        {
            NodoOrigenId = nodo.Id,
            FechaHoraUtc = DateTime.UtcNow,
            TipoAlerta = "IncendioFlooding",
            ValorDetectado = gasSpike,
            MensajeIdUnico = msgId,
            Atendida = false,
            Origen = "Simulada"
        };

        await _context.Alertas.AddAsync(alerta);

        // Lectura crítica asociada
        var lectura = new LecturaTelemetria
        {
            NodoId = nodo.Id,
            FechaHoraUtc = alerta.FechaHoraUtc,
            TemperaturaAmbienteC = tempSpike,
            TemperaturaSueloC = 28.5,
            HumedadAmbientePct = 12.0,
            HumedadSueloPct = 22.0,
            GasHumoPpm = gasSpike,
            VoltajeBateria = 3.75,
            FlagsEstado = 0b00001000, // MQ-2 alert
            Origen = "Simulada"
        };

        await _context.Lecturas.AddAsync(lectura);
        await _context.SaveChangesAsync();

        return StatusCode(201, new
        {
            mensaje = "¡SIMULACIÓN DE INCENDIO PERIMETRAL DISPARADA EXITOSAMENTE!",
            alerta = new
            {
                alerta.Id,
                nodo = nodo.CodigoNodo,
                alerta.TipoAlerta,
                gasHumoPpm = gasSpike,
                temperaturaAmbienteC = tempSpike,
                alerta.MensajeIdUnico,
                alerta.FechaHoraUtc
            }
        });
    }
}
