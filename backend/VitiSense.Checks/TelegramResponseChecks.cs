using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using VitiSense.Api.Campo;

public static class TelegramResponseChecks
{
    public static async Task<int> Run()
    {
        var handler = new CaptureHandler();
        using var client = new TelegramService(Options.Create(new TelegramOptions { Token = "falso-sin-red" }), handler);
        var persisted = new JsonObject { ["chat_id"] = 123L, ["text"] = "Respuesta simulada", ["reply_markup"] = null };
        await client.Call("sendMessage", persisted);
        if (handler.LastPayload!.AsObject().ContainsKey("reply_markup")) throw new Exception("No enviar reply_markup nulo a Telegram");
        if (!persisted.ContainsKey("reply_markup")) throw new Exception("No modificar el payload persistido al normalizarlo");
        Console.WriteLine("RESPUESTA 1: Transporte omite teclado nulo incluso para respuestas antiguas, sin modificar la cola");
        var keyboard = new JsonObject { ["keyboard"] = new JsonArray(new JsonArray(new JsonObject { ["text"] = "Compartir mi contacto", ["request_contact"] = true })) };
        await client.Call("sendMessage", new JsonObject { ["chat_id"] = 123L, ["text"] = "Invitacion simulada", ["reply_markup"] = keyboard });
        if (!JsonNode.DeepEquals(handler.LastPayload!["reply_markup"], keyboard)) throw new Exception("Conservar teclado de contacto");
        Console.WriteLine("RESPUESTA 2: Teclado de compartir contacto se conserva; ninguna llamada sale a Internet");
        return 2;
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public JsonNode? LastPayload { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastPayload = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"ok\":true,\"result\":{\"message_id\":1}}", Encoding.UTF8, "application/json") };
        }
    }
}
