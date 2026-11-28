using System.Text.Json.Serialization;

namespace VitiSense.Api.Models;

public class LecturaTelemetria
{
    public string Origen { get; set; } = "Desconocida";
    public long Id { get; set; }
    public int NodoId { get; set; }

    [JsonIgnore]
    public NodoCampo? Nodo { get; set; }

    public DateTime FechaHoraUtc { get; set; } = DateTime.UtcNow;

    // Reflejo de trama binaria ESP32 (~12 bytes)
    // Campos opcionales: null cuando el nodo fisico no tiene ese sensor (el enlace live no los inventa)
    public double? TemperaturaSueloC { get; set; } // DS18B20 (int16 / 100)
    public double HumedadSueloPct { get; set; }   // Sensor capacitivo ADC1 (uint16 / 100)
    public double TemperaturaAmbienteC { get; set; }
    public double HumedadAmbientePct { get; set; }
    public double? GasHumoPpm { get; set; }        // Sensor MQ-2
    public double? LluviaMm { get; set; }          // Sensor de lluvia / pluviometro (mm/h, 0.0 en seco)
    public double? VoltajeBateria { get; set; }    // 3.0V - 4.2V
    public byte FlagsEstado { get; set; }         // Bitmask telemetría

    // Enlace live de hardware (/api/telemetria/nodo-live): HumedadSueloPct guarda el valor suavizado
    // (promedio movil de 5 lecturas) y estos campos conservan el dato crudo del sensor.
    public double? HumedadSueloCrudaPct { get; set; }
    public int? SueloRawAdc { get; set; }
}
