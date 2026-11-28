using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace VitiSense.Api.Campo;
public interface ITelegramTransport
{
    Task<JsonNode> Call(string method, JsonNode payload, CancellationToken ct = default);
    Task<byte[]> Download(string fileId, CancellationToken ct = default);
}
public class TelegramDeliveryException(int retrySeconds = 30, string codigo = "ErrorConexion") : Exception("Telegram no esta disponible temporalmente.")
{ public int RetrySeconds { get; } = retrySeconds; public string Codigo { get; } = codigo; }

// Cliente propio sin logging de HttpClient: el token forma parte de la URL de Telegram y nunca debe aparecer en logs.
public sealed class TelegramService : ITelegramTransport, IDisposable
{
    private readonly IOptions<TelegramOptions> options;
    private readonly HttpClient http;
    public TelegramService(IOptions<TelegramOptions> options)
        : this(options, new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(5), AllowAutoRedirect = false }) { }
    // Permite comprobar el JSON HTTP sin contactar Telegram ni enviar mensajes reales.
    public TelegramService(IOptions<TelegramOptions> options, HttpMessageHandler handler)
    {
        this.options = options;
        http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    }
    public async Task<JsonNode> Call(string method, JsonNode payload, CancellationToken ct = default)
    {
        try
        {
            // Telegram espera un objeto de teclado o que se omita reply_markup, no null.
            // Normalizar tambien las respuestas ya persistidas, sin borrar ni reescribir la cola.
            var request = payload.DeepClone();
            if (request is JsonObject obj && obj.TryGetPropertyValue("reply_markup", out var markup) && markup == null)
                obj.Remove("reply_markup");
            using var response = await http.PostAsJsonAsync($"https://api.telegram.org/bot{options.Value.Token}/{method}", request, ct);
            var body = await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken: ct);
            if (!response.IsSuccessStatusCode || body?["ok"]?.GetValue<bool>() != true) {
                var code = body?["error_code"]?.GetValue<int>() ?? (int)response.StatusCode;
                throw new TelegramDeliveryException(Math.Clamp(body?["parameters"]?["retry_after"]?.GetValue<int>() ?? 30, 1, 3600),
                    code is 401 or 404 ? "CredencialesRechazadas" : code == 409 ? "ConflictoReceptor" : code == 429 ? "LimiteTelegram" : "ErrorConexion");
            }
            return body["result"]?.DeepClone() ?? new JsonObject();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (TelegramDeliveryException) { throw; }
        catch { throw new TelegramDeliveryException(); }
    }
    public async Task<byte[]> Download(string fileId, CancellationToken ct = default)
    {
        var file = await Call("getFile", new JsonObject { ["file_id"] = fileId }, ct);
        if ((file["file_size"]?.GetValue<long>() ?? 0) > 5_242_880) throw new CampoException("La foto supera 5 MB.");
        var path = file["file_path"]?.GetValue<string>() ?? "";
        if (path.Contains("..") || !System.Text.RegularExpressions.Regex.IsMatch(path, @"^[A-Za-z0-9_\-/\.]+$")) throw new CampoException("Archivo no disponible.");
        try
        {
            using var response = await http.GetAsync($"https://api.telegram.org/file/bot{options.Value.Token}/{path}", HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > 5_242_880) throw new CampoException("El archivo supera 5 MB.");
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var output = new MemoryStream(); var buffer = new byte[16_384]; int read;
            while ((read = await stream.ReadAsync(buffer, ct)) > 0)
            { if (output.Length + read > 5_242_880) throw new CampoException("El archivo supera 5 MB."); await output.WriteAsync(buffer.AsMemory(0, read), ct); }
            return output.ToArray();
        }
        catch (CampoException) { throw; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { throw new TelegramDeliveryException(); }
    }
    public void Dispose() => http.Dispose();
}
