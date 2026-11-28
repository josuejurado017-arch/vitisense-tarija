using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text.Json;
using VitiSense.Api.Data;
using VitiSense.Api.Models;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class FincasController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public FincasController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var fincas = await _context.Fincas
            .AsNoTracking()
            .OrderBy(f => f.Id)
            .Select(f => new
            {
                f.Id,
                f.Codigo,
                f.Nombre,
                f.UbicacionTarija,
                f.SuperficieHa,
                f.PerfilTopografico,
                f.VerticesPoligonoJson,
                f.GatewayAsignado,
                TotalParcelas = f.Parcelas.Count,
                TotalNodos = f.Nodos.Count(n => n.NivelCascada > 0),
                TotalLotes = f.Lotes.Count
            })
            .ToListAsync();

        return Ok(fincas);
    }

    [HttpPost]
    [Authorize(Roles = $"{RolesUsuario.AdminEnologoBodega},{RolesUsuario.SoporteIoTVitiSense}")]
    public async Task<IActionResult> Create([FromBody] CrearFincaDto? dto)
    {
        if (dto == null || string.IsNullOrWhiteSpace(dto.Nombre) || string.IsNullOrWhiteSpace(dto.UbicacionTarija))
        {
            return BadRequest(new { mensaje = "El nombre de la finca y su ubicacion en Tarija son obligatorios." });
        }

        if (dto.SuperficieHa <= 0 || dto.SuperficieHa > 500)
        {
            return BadRequest(new { mensaje = "La superficie en hectareas debe estar entre 0.5 y 500 ha." });
        }

        var perfil = dto.PerfilTopografico switch
        {
            "ValleEnL" => "ValleEnL",
            "TerrazaRio" => "TerrazaRio",
            _ => "PoligonoQuebrada"
        };

        var totalFincas = await _context.Fincas.CountAsync();
        var seq = totalFincas + 1;

        var rawPrefix = new string(dto.Nombre.ToUpperInvariant().Where(char.IsLetter).Take(3).ToArray());
        if (rawPrefix.Length < 2) rawPrefix = $"F{seq:00}";
        var codigoFinca = $"FIN-{rawPrefix}-{seq:00}";
        while (await _context.Fincas.AnyAsync(f => f.Codigo == codigoFinca))
        {
            seq++;
            codigoFinca = $"FIN-{rawPrefix}-{seq:00}";
        }

        var gatewayCode = string.IsNullOrWhiteSpace(dto.GatewayAsignado)
            ? $"GW-{seq:00}"
            : dto.GatewayAsignado.Trim().ToUpperInvariant();
        while (await _context.Nodos.AnyAsync(n => n.CodigoNodo == gatewayCode))
        {
            seq++;
            gatewayCode = $"GW-{seq:00}";
        }

        // Generar poligono irregular escalado de forma realista segun el perfil y las hectareas
        var escala = Math.Clamp(Math.Sqrt(dto.SuperficieHa / 12.0), 0.72, 1.15);
        var (vertices, gwPos, puntosNodos) = ConstruirGeometriaPerfil(perfil, escala);

        var finca = new FincaVinedo
        {
            Codigo = codigoFinca,
            Nombre = dto.Nombre.Trim(),
            UbicacionTarija = dto.UbicacionTarija.Trim(),
            SuperficieHa = Math.Round(dto.SuperficieHa, 2),
            PerfilTopografico = perfil,
            VerticesPoligonoJson = JsonSerializer.Serialize(vertices),
            GatewayAsignado = gatewayCode
        };

        await _context.Fincas.AddAsync(finca);
        await _context.SaveChangesAsync();

        // Crear 2 cuarteles base dentro de la nueva finca
        var variedad1 = string.IsNullOrWhiteSpace(dto.VariedadPrincipal) ? "Syrah" : dto.VariedadPrincipal.Trim();
        var variedad2 = variedad1.Equals("Malbec", StringComparison.OrdinalIgnoreCase) ? "Cabernet Sauvignon" : "Malbec";
        var ha1 = Math.Round(finca.SuperficieHa * 0.55, 2);
        var ha2 = Math.Round(finca.SuperficieHa - ha1, 2);

        var p1 = new ParcelaVinedo
        {
            FincaId = finca.Id,
            Nombre = $"{finca.Nombre} — Cuartel Alto",
            VariedadUva = variedad1,
            Hectareas = ha1,
            UmbralHumedadMinPct = 36.0
        };
        var p2 = new ParcelaVinedo
        {
            FincaId = finca.Id,
            Nombre = $"{finca.Nombre} — Cuartel Ribera",
            VariedadUva = variedad2,
            Hectareas = ha2,
            UmbralHumedadMinPct = 39.0
        };
        await _context.Parcelas.AddRangeAsync(p1, p2);
        await _context.SaveChangesAsync();

        // Registrar Gateway fisico si no existe
        if (!await _context.Gateways.AnyAsync(g => g.CodigoGateway == gatewayCode))
        {
            var hex = Convert.ToHexString(RandomNumberGenerator.GetBytes(6));
            await _context.Gateways.AddAsync(new GatewayDispositivo
            {
                CodigoGateway = gatewayCode,
                NombreUbicacion = $"Torre Solar {finca.Nombre} ({finca.UbicacionTarija})",
                DireccionIpLocal = $"192.168.1.{50 + seq}",
                PuertoHttp = 80,
                ModoComunicacion = "PushDesdeGateway",
                ApiKey = $"VS-{gatewayCode.Replace("-", "")}-{hex}",
                IntervaloSincronizacionMin = 20,
                UltimaConexionUtc = DateTime.UtcNow,
                Estado = "EnLinea",
                NotasTecnicas = $"Gateway ESP32-S3 solar asignado a {finca.Nombre}."
            });
        }

        // Crear nodo Gateway (Nivel 0) en punto alto + 4 nodos ESP-NOW iniciales dentro del poligono
        var gwNodo = new NodoCampo
        {
            FincaId = finca.Id,
            ParcelaId = p1.Id,
            CodigoNodo = gatewayCode,
            Latitud = -21.5950 + (seq * 0.008),
            Longitud = -64.6900 - (seq * 0.006),
            PosicionX3D = gwPos.x,
            PosicionZ3D = gwPos.z,
            NivelCascada = 0,
            PorcentajeBateria = 100,
            RssiDbm = 0,
            CicloDeepSleepMin = 0,
            Estado = "Activo"
        };
        await _context.Nodos.AddAsync(gwNodo);
        await _context.SaveChangesAsync();

        var nodosCreados = new List<NodoCampo>();
        for (int i = 0; i < puntosNodos.Length; i++)
        {
            var pt = puntosNodos[i];
            var codNodo = $"{rawPrefix}{seq}-{i + 1:00}";
            while (await _context.Nodos.AnyAsync(n => n.CodigoNodo == codNodo))
            {
                codNodo = $"{rawPrefix}{seq}-{i + 10:00}";
            }
            var padreId = i < 2 ? gwNodo.Id : nodosCreados[i - 2].Id;
            var nodo = new NodoCampo
            {
                FincaId = finca.Id,
                ParcelaId = i < 2 ? p1.Id : p2.Id,
                CodigoNodo = codNodo,
                Latitud = gwNodo.Latitud + (pt.z * 0.00004),
                Longitud = gwNodo.Longitud + (pt.x * 0.00004),
                PosicionX3D = pt.x,
                PosicionZ3D = pt.z,
                NivelCascada = i < 2 ? 1 : 2,
                NodoPadreId = padreId,
                TieneSensorHumoMq2 = i >= 2,
                PorcentajeBateria = 92 - (i * 3),
                RssiDbm = -68 - (i * 3),
                CicloDeepSleepMin = 20,
                Estado = "Activo"
            };
            await _context.Nodos.AddAsync(nodo);
            await _context.SaveChangesAsync();
            nodosCreados.Add(nodo);

            // Sembrar 8 lecturas iniciales para el heatmap IDW y modelo IA
            for (int step = 7; step >= 0; step--)
            {
                await _context.Lecturas.AddAsync(new LecturaTelemetria
                {
                    NodoId = nodo.Id,
                    FechaHoraUtc = DateTime.UtcNow.AddMinutes(-step * 20),
                    TemperaturaSueloC = Math.Round(19.5 + (i * 0.8), 2),
                    HumedadSueloPct = Math.Round(i < 2 ? 43.0 - (step * 0.1) : 34.5 + (step * 0.1), 2),
                    TemperaturaAmbienteC = 23.6,
                    HumedadAmbientePct = 44.0,
                    GasHumoPpm = nodo.TieneSensorHumoMq2 ? 12.0 : 0.0,
                    LluviaMm = 0.0,
                    VoltajeBateria = 4.05,
                    FlagsEstado = 0b00000100
                });
            }
        }

        // Lote de vendimia base
        await _context.Lotes.AddAsync(new LoteCosecha
        {
            FincaId = finca.Id,
            ParcelaId = p1.Id,
            CodigoLote = $"KHL-2026-{rawPrefix}{seq:00}",
            GradosBrixActuales = 21.4,
            RendimientoEstimadoKg = Math.Round(finca.SuperficieHa * 1550, 0),
            EstadoFenologico = "Maduración"
        });

        await _context.SaveChangesAsync();

        return StatusCode(201, new
        {
            mensaje = $"Finca {finca.Nombre} registrada y renderizada con {nodosCreados.Count} nodos ESP-NOW y gateway {gatewayCode}.",
            finca = new
            {
                finca.Id,
                finca.Codigo,
                finca.Nombre,
                finca.UbicacionTarija,
                finca.SuperficieHa,
                finca.PerfilTopografico,
                finca.VerticesPoligonoJson,
                finca.GatewayAsignado,
                TotalParcelas = 2,
                TotalNodos = nodosCreados.Count,
                TotalLotes = 1
            }
        });
    }

    private static (double[][] vertices, (double x, double z) gw, (double x, double z)[] nodos) ConstruirGeometriaPerfil(string perfil, double escala)
    {
        double[][] basePoly;
        (double x, double z) gw;
        (double x, double z)[] nodos;

        if (perfil == "ValleEnL")
        {
            basePoly = new[]
            {
                new[] { -92.0, -82.0 }, new[] { -14.0, -86.0 }, new[] { -4.0, -10.0 },
                new[] { 86.0, -6.0 }, new[] { 96.0, 48.0 }, new[] { 60.0, 84.0 },
                new[] { -20.0, 88.0 }, new[] { -82.0, 72.0 }, new[] { -98.0, 4.0 }
            };
            gw = (-54.0, -54.0);
            nodos = new[] { (-48.0, -16.0), (-52.0, 42.0), (14.0, 36.0), (62.0, 44.0) };
        }
        else if (perfil == "TerrazaRio")
        {
            basePoly = new[]
            {
                new[] { -92.0, -48.0 }, new[] { -20.0, -76.0 }, new[] { 64.0, -62.0 },
                new[] { 100.0, -22.0 }, new[] { 82.0, 38.0 }, new[] { 14.0, 66.0 },
                new[] { -56.0, 52.0 }, new[] { -98.0, 10.0 }
            };
            gw = (-38.0, -42.0);
            nodos = new[] { (26.0, -34.0), (-42.0, 6.0), (18.0, 22.0), (62.0, 12.0) };
        }
        else
        {
            basePoly = new[]
            {
                new[] { -96.0, -80.0 }, new[] { -16.0, -92.0 }, new[] { 78.0, -74.0 },
                new[] { 102.0, -12.0 }, new[] { 90.0, 52.0 }, new[] { 40.0, 88.0 },
                new[] { -28.0, 74.0 }, new[] { -86.0, 60.0 }, new[] { -104.0, -10.0 }
            };
            gw = (-16.0, -56.0);
            nodos = new[] { (-42.0, -12.0), (42.0, -18.0), (-34.0, 42.0), (44.0, 44.0) };
        }

        var scaledPoly = basePoly.Select(p => new[] { Math.Round(p[0] * escala, 1), Math.Round(p[1] * escala, 1) }).ToArray();
        var scaledGw = (Math.Round(gw.x * escala, 1), Math.Round(gw.z * escala, 1));
        var scaledNodos = nodos.Select(p => (Math.Round(p.x * escala, 1), Math.Round(p.z * escala, 1))).ToArray();
        return (scaledPoly, scaledGw, scaledNodos);
    }
}

public class CrearFincaDto
{
    public string Nombre { get; set; } = string.Empty;
    public string UbicacionTarija { get; set; } = string.Empty;
    public double SuperficieHa { get; set; } = 10.0;
    public string PerfilTopografico { get; set; } = "PoligonoQuebrada";
    public string? VariedadPrincipal { get; set; } = "Syrah";
    public string? GatewayAsignado { get; set; }
}
