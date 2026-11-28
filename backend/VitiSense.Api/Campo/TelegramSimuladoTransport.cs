using System.Text.Json.Nodes;

namespace VitiSense.Api.Campo;

/// <summary>
/// Transporte exclusivo de pruebas locales. No abre sockets ni envia mensajes a personas reales:
/// simula las respuestas de la API de Telegram y mantiene la cola/outbox funcional.
/// Se activa solo con Telegram:Simulado=true, nunca en la configuracion de produccion.
/// </summary>
public sealed class TelegramSimuladoTransport : ITelegramTransport
{
    public System.Collections.Concurrent.ConcurrentQueue<Exception> Fallos { get; } = new();
    public System.Collections.Concurrent.ConcurrentQueue<JsonNode> Entradas { get; } = new();
    private long messageId;
    private static readonly byte[] Png1x1 = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/lVEAAAAASUVORK5CYII=");

    public Task<JsonNode> Call(string method, JsonNode payload, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (method is "sendMessage" && Fallos.TryDequeue(out var failure)) throw failure;
        if (method == "getUpdates") {
            var entries = new JsonArray();
            while (Entradas.TryDequeue(out var update)) entries.Add(update);
            return Task.FromResult<JsonNode>(entries);
        }
        JsonNode result = method switch
        {
            "getMe" => new JsonObject { ["id"]=123456789L, ["is_bot"]=true, ["username"]="vitisense_pruebas_bot" },
            "getWebhookInfo" => new JsonObject { ["url"] = "", ["has_custom_certificate"] = false },
            "getUpdates" => new JsonArray(),
            "getFile" => new JsonObject { ["file_path"] = "simulado/foto.png", ["file_size"] = Png1x1.Length },
            _ => new JsonObject { ["message_id"] = ++messageId, ["ok"] = true }
        };
        return Task.FromResult(result);
    }

    public Task<byte[]> Download(string fileId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Png1x1.ToArray());
    }
}
