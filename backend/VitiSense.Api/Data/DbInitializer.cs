using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Models;

namespace VitiSense.Api.Data;

public static class DbInitializer
{
    public static async Task SeedAsync(VitiSenseDbContext context)
    {
        // 1. Parcelas
        if (!await context.Parcelas.AnyAsync())
        {
            var parcelas = new List<ParcelaVinedo>
            {
                new() { Nombre = "Sector Tolomosa Norte", VariedadUva = "Syrah", Hectareas = 4.5, UmbralHumedadMinPct = 35.0 },
                new() { Nombre = "Sector Uriondo Sur", VariedadUva = "Tannat", Hectareas = 6.2, UmbralHumedadMinPct = 38.0 },
                new() { Nombre = "Parcela Lazaretto", VariedadUva = "Moscatel de Alejandría", Hectareas = 3.8, UmbralHumedadMinPct = 40.0 }
            };
            await context.Parcelas.AddRangeAsync(parcelas);
            await context.SaveChangesAsync();
        }

        // 2. Operarios
        if (!await context.Operarios.AnyAsync())
        {
            var operarios = new List<Operario>
            {
                new() { Nombre = "Ing. Marcelo Barrenechea", Ci = "5049381-TJ", Cargo = "Enólogo" },
                new() { Nombre = "Ramiro Farfán", Ci = "4219803-TJ", Cargo = "Regador" },
                new() { Nombre = "Javier Zenteno", Ci = "5938210-TJ", Cargo = "Técnico Redes/Dron" },
                new() { Nombre = "Don Eustaquio Vaca", Ci = "3829104-TJ", Cargo = "Podador" }
            };
            await context.Operarios.AddRangeAsync(operarios);
            await context.SaveChangesAsync();
        }

        // 3. Insumos Agrícolas
        if (!await context.Insumos.AnyAsync())
        {
            var insumos = new List<InsumoAgricola>
            {
                new() { Nombre = "Nitrato de Potasio Soluble (KNO3)", Categoria = "Fertilizante", StockActual = 350.0, Unidad = "Kg", StockMinimo = 100.0, CostoUnitarioBob = 45.50m },
                new() { Nombre = "Sulfato de Cobre Pentahidratado", Categoria = "Fitosanitario", StockActual = 120.0, Unidad = "Kg", StockMinimo = 50.0, CostoUnitarioBob = 38.00m },
                new() { Nombre = "Manguera Goteo Autocompensante 16mm", Categoria = "RepuestoRiego", StockActual = 500.0, Unidad = "m", StockMinimo = 150.0, CostoUnitarioBob = 4.20m },
                new() { Nombre = "Diésel B100 Motobomba", Categoria = "Combustible", StockActual = 200.0, Unidad = "L", StockMinimo = 80.0, CostoUnitarioBob = 3.72m }
            };
            await context.Insumos.AddRangeAsync(insumos);
            await context.SaveChangesAsync();
        }

        // 4. Lotes de Cosecha
        if (!await context.Lotes.AnyAsync())
        {
            var p1 = await context.Parcelas.FirstAsync(p => p.Nombre.Contains("Tolomosa"));
            var p2 = await context.Parcelas.FirstAsync(p => p.Nombre.Contains("Uriondo"));
            var p3 = await context.Parcelas.FirstAsync(p => p.Nombre.Contains("Lazaretto"));

            var lotes = new List<LoteCosecha>
            {
                new() { ParcelaId = p1.Id, CodigoLote = "LOTE-SYRAH-2026-A", GradosBrixActuales = 22.4, RendimientoEstimadoKg = 18500.0, EstadoFenologico = "Maduración" },
                new() { ParcelaId = p2.Id, CodigoLote = "LOTE-TANNAT-2026-B", GradosBrixActuales = 24.1, RendimientoEstimadoKg = 26000.0, EstadoFenologico = "ListoCosecha" },
                new() { ParcelaId = p3.Id, CodigoLote = "LOTE-MOSCATEL-2026-C", GradosBrixActuales = 19.8, RendimientoEstimadoKg = 14200.0, EstadoFenologico = "Envero" }
            };
            await context.Lotes.AddRangeAsync(lotes);
            await context.SaveChangesAsync();
        }

        // 5. Nodos de Campo (Gateway + 12 Nodos en Cascada)
        if (!await context.Nodos.AnyAsync())
        {
            // Coordenadas base: Tolomosa Grande, Tarija (-21.5830, -64.7890)
            var gw = new NodoCampo
            {
                CodigoNodo = "GW-01",
                Latitud = -21.58300,
                Longitud = -64.78900,
                PosicionX3D = 0.0,
                PosicionZ3D = 0.0,
                NivelCascada = 0,
                NodoPadreId = null,
                NodoPadreRespaldoId = null,
                TieneSensorHumoMq2 = false,
                PorcentajeBateria = 100,
                RssiDbm = 0,
                CicloDeepSleepMin = 0,
                Estado = "Activo"
            };
            await context.Nodos.AddAsync(gw);
            await context.SaveChangesAsync();

            // Nivel 1 (Repetidores enlace directo a GW-01)
            var v01 = new NodoCampo { CodigoNodo = "V-01", Latitud = -21.58180, Longitud = -64.79050, PosicionX3D = -35.0, PosicionZ3D = -25.0, NivelCascada = 1, NodoPadreId = gw.Id, TieneSensorHumoMq2 = false, PorcentajeBateria = 96, RssiDbm = -66, Estado = "Activo" };
            var v02 = new NodoCampo { CodigoNodo = "V-02", Latitud = -21.58150, Longitud = -64.78750, PosicionX3D = 30.0, PosicionZ3D = -30.0, NivelCascada = 1, NodoPadreId = gw.Id, TieneSensorHumoMq2 = false, PorcentajeBateria = 94, RssiDbm = -68, Estado = "Activo" };
            var v03 = new NodoCampo { CodigoNodo = "V-03", Latitud = -21.58420, Longitud = -64.78720, PosicionX3D = 35.0, PosicionZ3D = 25.0, NivelCascada = 1, NodoPadreId = gw.Id, TieneSensorHumoMq2 = false, PorcentajeBateria = 97, RssiDbm = -65, Estado = "Activo" };
            var v04 = new NodoCampo { CodigoNodo = "V-04", Latitud = -21.58450, Longitud = -64.79020, PosicionX3D = -25.0, PosicionZ3D = 35.0, NivelCascada = 1, NodoPadreId = gw.Id, TieneSensorHumoMq2 = false, PorcentajeBateria = 92, RssiDbm = -70, Estado = "Activo" };

            await context.Nodos.AddRangeAsync(v01, v02, v03, v04);
            await context.SaveChangesAsync();

            // Nivel 2 (Intermedios con enlaces de respaldo)
            var v05 = new NodoCampo { CodigoNodo = "V-05", Latitud = -21.58050, Longitud = -64.79200, PosicionX3D = -60.0, PosicionZ3D = -45.0, NivelCascada = 2, NodoPadreId = v01.Id, NodoPadreRespaldoId = v04.Id, TieneSensorHumoMq2 = false, PorcentajeBateria = 91, RssiDbm = -72, Estado = "Activo" };
            var v06 = new NodoCampo { CodigoNodo = "V-06", Latitud = -21.58000, Longitud = -64.78600, PosicionX3D = 55.0, PosicionZ3D = -55.0, NivelCascada = 2, NodoPadreId = v02.Id, NodoPadreRespaldoId = v01.Id, TieneSensorHumoMq2 = false, PorcentajeBateria = 89, RssiDbm = -74, Estado = "Activo" };
            var v07 = new NodoCampo { CodigoNodo = "V-07", Latitud = -21.58550, Longitud = -64.78550, PosicionX3D = 65.0, PosicionZ3D = 45.0, NivelCascada = 2, NodoPadreId = v03.Id, NodoPadreRespaldoId = v02.Id, TieneSensorHumoMq2 = false, PorcentajeBateria = 93, RssiDbm = -71, Estado = "Activo" };
            var v08 = new NodoCampo { CodigoNodo = "V-08", Latitud = -21.58600, Longitud = -64.79150, PosicionX3D = -50.0, PosicionZ3D = 65.0, NivelCascada = 2, NodoPadreId = v04.Id, NodoPadreRespaldoId = v03.Id, TieneSensorHumoMq2 = false, PorcentajeBateria = 88, RssiDbm = -75, Estado = "Activo" };

            await context.Nodos.AddRangeAsync(v05, v06, v07, v08);
            await context.SaveChangesAsync();

            // Nivel 3 (Hojas y Perímetro con sensores MQ-2)
            var v09 = new NodoCampo { CodigoNodo = "V-09", Latitud = -21.57920, Longitud = -64.79320, PosicionX3D = -85.0, PosicionZ3D = -30.0, NivelCascada = 3, NodoPadreId = v05.Id, NodoPadreRespaldoId = v08.Id, TieneSensorHumoMq2 = false, PorcentajeBateria = 86, RssiDbm = -77, Estado = "Activo" };
            var v10 = new NodoCampo { CodigoNodo = "V-10", Latitud = -21.57880, Longitud = -64.78450, PosicionX3D = 80.0, PosicionZ3D = -80.0, NivelCascada = 3, NodoPadreId = v06.Id, NodoPadreRespaldoId = v05.Id, TieneSensorHumoMq2 = true, PorcentajeBateria = 84, RssiDbm = -79, Estado = "Activo" };
            var v11 = new NodoCampo { CodigoNodo = "V-11", Latitud = -21.58680, Longitud = -64.78400, PosicionX3D = 95.0, PosicionZ3D = 60.0, NivelCascada = 3, NodoPadreId = v07.Id, NodoPadreRespaldoId = v06.Id, TieneSensorHumoMq2 = true, PorcentajeBateria = 87, RssiDbm = -78, Estado = "Activo" };
            var v12 = new NodoCampo { CodigoNodo = "V-12", Latitud = -21.58720, Longitud = -64.79300, PosicionX3D = -75.0, PosicionZ3D = 90.0, NivelCascada = 3, NodoPadreId = v08.Id, NodoPadreRespaldoId = v07.Id, TieneSensorHumoMq2 = true, PorcentajeBateria = 82, RssiDbm = -81, Estado = "Activo" };

            await context.Nodos.AddRangeAsync(v09, v10, v11, v12);
            await context.SaveChangesAsync();
        }

        // 6. Labores Iniciales
        if (!await context.Labores.AnyAsync())
        {
            var p1 = await context.Parcelas.FirstAsync(p => p.Nombre.Contains("Tolomosa"));
            var p2 = await context.Parcelas.FirstAsync(p => p.Nombre.Contains("Uriondo"));
            var opRegador = await context.Operarios.FirstAsync(o => o.Cargo == "Regador");
            var opEnologo = await context.Operarios.FirstAsync(o => o.Cargo == "Enólogo");
            var insKNO3 = await context.Insumos.FirstAsync(i => i.Nombre.Contains("Nitrato"));
            var insCobre = await context.Insumos.FirstAsync(i => i.Nombre.Contains("Sulfato"));

            var labores = new List<LaborCampo>
            {
                new()
                {
                    ParcelaId = p1.Id,
                    OperarioId = opRegador.Id,
                    TipoLabor = "Fertirriego",
                    FechaUtc = DateTime.UtcNow.AddDays(-2),
                    Horas = 4.5,
                    InsumoId = insKNO3.Id,
                    CantidadUsada = 25.0,
                    CostoTotalBob = 25.0m * insKNO3.CostoUnitarioBob,
                    Notas = "Aplicación de floración según cronograma agronómico."
                },
                new()
                {
                    ParcelaId = p2.Id,
                    OperarioId = opEnologo.Id,
                    TipoLabor = "Control Fitosanitario",
                    FechaUtc = DateTime.UtcNow.AddDays(-1),
                    Horas = 3.0,
                    InsumoId = insCobre.Id,
                    CantidadUsada = 10.0,
                    CostoTotalBob = 10.0m * insCobre.CostoUnitarioBob,
                    Notas = "Prevención de mildiú tras lluvia en Uriondo."
                }
            };

            await context.Labores.AddRangeAsync(labores);
            await context.SaveChangesAsync();
        }

        // 7. Lecturas Iniciales de Telemetría
        if (!await context.Lecturas.AnyAsync())
        {
            var nodos = await context.Nodos.Where(n => n.NivelCascada > 0).ToListAsync();
            var random = new Random(42);
            var lecturas = new List<LecturaTelemetria>();

            foreach (var nodo in nodos)
            {
                for (int i = 5; i >= 0; i--)
                {
                    lecturas.Add(new LecturaTelemetria
                    {
                        NodoId = nodo.Id,
                        FechaHoraUtc = DateTime.UtcNow.AddMinutes(-i * 20),
                        TemperaturaSueloC = Math.Round(18.0 + (random.NextDouble() * 3.5), 2),
                        HumedadSueloPct = Math.Round(39.0 + (random.NextDouble() * 8.0), 2),
                        TemperaturaAmbienteC = Math.Round(23.0 + (random.NextDouble() * 4.0), 2),
                        HumedadAmbientePct = Math.Round(42.0 + (random.NextDouble() * 6.0), 2),
                        GasHumoPpm = nodo.TieneSensorHumoMq2 ? Math.Round(12.0 + (random.NextDouble() * 8.0), 2) : 0.0,
                        VoltajeBateria = Math.Round(3.85 + (random.NextDouble() * 0.25), 2),
                        FlagsEstado = 0b00000100 // Sync OK
                    });
                }
            }

            await context.Lecturas.AddRangeAsync(lecturas);
            await context.SaveChangesAsync();
        }
    }
}
