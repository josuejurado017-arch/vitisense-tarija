using System.Text.Json;
using System.Text.Json.Serialization;

namespace VitiSense.Api.DTOs;

/// <summary>Lectura de un nodo fisico reenviada por el puente de hardware (firmware/bridge_render.py).</summary>
public class NodoLiveDto
{
    /// <summary>Codigo del nodo ("V-01") o numero (1 -> "V-01").</summary>
    [JsonPropertyName("nodo_id")] public JsonElement NodoId { get; set; }
    [JsonPropertyName("finca")] public string? Finca { get; set; }
    [JsonPropertyName("temperatura_aire")] public double? TemperaturaAire { get; set; }
    [JsonPropertyName("humedad_aire")] public double? HumedadAire { get; set; }
    [JsonPropertyName("humedad_suelo")] public double? HumedadSuelo { get; set; }
    [JsonPropertyName("suelo_raw")] public int? SueloRaw { get; set; }
    /// <summary>ISO 8601; sin zona horaria se interpreta como hora local de Bolivia (UTC-4).</summary>
    [JsonPropertyName("fecha_hora")] public string? FechaHora { get; set; }

    // Alias del historial del nodo fisico (API local en el puerto 8000): nodo, temp_aire, hum_aire, suelo_pct
    [JsonPropertyName("nodo")] public JsonElement NodoAlias { get; set; }
    [JsonPropertyName("temp_aire")] public double? TempAireAlias { get; set; }
    [JsonPropertyName("hum_aire")] public double? HumAireAlias { get; set; }
    [JsonPropertyName("suelo_pct")] public double? SueloPctAlias { get; set; }

    /// <summary>Unifica nombres oficiales y alias del hardware antes de validar.</summary>
    public void AplicarAlias()
    {
        if (NodoId.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) NodoId = NodoAlias;
        TemperaturaAire ??= TempAireAlias;
        HumedadAire ??= HumAireAlias;
        HumedadSuelo ??= SueloPctAlias;
    }
}
