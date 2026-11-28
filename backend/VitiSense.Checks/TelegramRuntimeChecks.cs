using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VitiSense.Api.Campo;
using VitiSense.Api.Data;
using VitiSense.Api.SantaAna;

public static class TelegramRuntimeChecks
{
    private sealed class Probe(string behavior, string username = "vitisense_pruebas_bot", long botId = 123456789) : ITelegramTransport
    {
        public int Calls { get; private set; }
        public int Polls { get; private set; }
        public int GetMe { get; private set; }
        private readonly TelegramSimuladoTransport simulated = new();
        public Task<JsonNode> Call(string method, JsonNode payload, CancellationToken ct = default)
        {
            Calls++;
            if(method=="getMe") {
                GetMe++;
                if(behavior=="Rejected") throw new TelegramDeliveryException(30,"CredencialesRechazadas");
                if(behavior=="Network") throw new TelegramDeliveryException();
                return Task.FromResult<JsonNode>(new JsonObject { ["id"]=botId, ["is_bot"]=true, ["username"]=username });
            }
            if(method=="getWebhookInfo" && behavior=="Webhook") return Task.FromResult<JsonNode>(new JsonObject {["url"]="https://external.invalid/existing"});
            if(method is "deleteWebhook" or "setWebhook") throw new Exception("No se debe modificar configuracion externa.");
            if(method=="getUpdates") Polls++;
            return simulated.Call(method,payload,ct);
        }
        public Task<byte[]> Download(string id,CancellationToken ct=default)=>simulated.Download(id,ct);
    }
    private static ServiceProvider Provider(string connection, TelegramOptions config, ITelegramTransport transport)
    {
        var s=new ServiceCollection();s.AddLogging();s.AddSingleton<IOptions<TelegramOptions>>(Options.Create(config));
        s.AddSingleton(transport);s.AddSingleton<TelegramRuntime>();s.AddSingleton<TelegramWorker>();
        s.AddScoped<CampoScope>();s.AddDbContext<VitiSenseDbContext>(o=>o.UseNpgsql(connection));
        s.AddScoped<CampoAccess>();s.AddScoped<LinkService>();s.AddScoped<TrabajoService>();s.AddScoped<BitacoraService>();s.AddScoped<SantaAnaService>();s.AddScoped<TelegramUpdateHandler>();s.AddScoped<NotificationService>();
        return s.BuildServiceProvider();
    }
    public static async Task<int> Run(string connection)
    {
        int checks=0;
        void Check(bool ok,string text) {if(!ok)throw new Exception(text);checks++;Console.WriteLine($"RUNTIME {checks}: {text}");}
        foreach(var test in new[] {("Disabled","Disabled","DesactivadoConfiguracion"),("Missing","Polling","FaltaToken"),("Rejected","Polling","CredencialesRechazadas"),("Network","Polling","ErrorConexion"),("Webhook","Polling","ConflictoWebhook")}) {
            var transport=new Probe(test.Item1);
            var config=new TelegramOptions {Mode=test.Item2, Token=test.Item1=="Missing"?"":"falso-solo-simulacion",Simulado=true};
            await using var p=Provider(connection,config,transport);var worker=p.GetRequiredService<TelegramWorker>();
            await worker.StartAsync(CancellationToken.None);
            try {
                for(int i=0;i<50 && p.GetRequiredService<TelegramRuntime>().Read().Estado!=test.Item3;i++) await Task.Delay(50);
                var status=p.GetRequiredService<TelegramRuntime>().Read();
                Check(status.Estado==test.Item3 && !status.ReceptorActivo,$"Diagnostico diferenciado: {test.Item3}");
                Check(test.Item1 is "Disabled" or "Missing" ? transport.Calls==0 : transport.GetMe>0,"Sin token/desactivado no hay llamadas; con credenciales se valida getMe");
                if(test.Item1=="Webhook") Check(transport.Polls==0,"Webhook externo impide polling; no se borra ni descarta nada");
                Check(!JsonSerializer.Serialize(status).Contains(config.Token,StringComparison.Ordinal) || config.Token.Length==0,"Diagnostico no contiene el token");
            } finally {await worker.StopAsync(CancellationToken.None);worker.Dispose();}
        }
        var wrong=new Probe("OK","otro_bot_314",314314315);
        var wrongOptions=new TelegramOptions {Mode="Polling",Token="falso-solo-simulacion",BotUsername="NovaCore314bot",Simulado=true};
        await using var wrongProvider=Provider(connection,wrongOptions,wrong);var wrongWorker=wrongProvider.GetRequiredService<TelegramWorker>();await wrongWorker.StartAsync(CancellationToken.None);
        try {
            for(int i=0;i<50 && wrongProvider.GetRequiredService<TelegramRuntime>().Read().Estado!="ErrorConfiguracion";i++)await Task.Delay(50);
            var bad=wrongProvider.GetRequiredService<TelegramRuntime>().Read();
            Check(bad.Estado=="ErrorConfiguracion" && !bad.ReceptorActivo && wrongOptions.BotUsername=="" && wrong.Polls==0,
                "getMe de otro bot no activa receptor ni deja nombre utilizable en invitaciones");
        } finally {await wrongWorker.StopAsync(CancellationToken.None);wrongWorker.Dispose();}

        var expected=new Probe("OK","NovaCore314bot",314314314);
        var expectedOptions=new TelegramOptions {Mode="Polling",Token="falso-solo-simulacion",BotUsername="NovaCore314bot",Simulado=true};
        await using var expectedProvider=Provider(connection,expectedOptions,expected);var expectedWorker=expectedProvider.GetRequiredService<TelegramWorker>();await expectedWorker.StartAsync(CancellationToken.None);
        try {
            for(int i=0;i<80 && !expectedProvider.GetRequiredService<TelegramRuntime>().Read().ReceptorActivo;i++)await Task.Delay(50);
            var verified=expectedProvider.GetRequiredService<TelegramRuntime>().Read();
            Check(verified.Estado=="Simulado" && verified.ReceptorActivo && expectedOptions.BotUsername=="NovaCore314bot" && expected.Polls>0,
                "getMe de NovaCore314bot fija la identidad verificada usada en invitaciones");
        } finally {await expectedWorker.StopAsync(CancellationToken.None);expectedWorker.Dispose();}

        var first=new Probe("OK");var options=new TelegramOptions {Mode="Polling",Token="falso-solo-simulacion",Simulado=true};
        await using var primary=Provider(connection,options,first);var receiver=primary.GetRequiredService<TelegramWorker>();await receiver.StartAsync(CancellationToken.None);
        try {
            for(int i=0;i<80 && !primary.GetRequiredService<TelegramRuntime>().Read().ReceptorActivo;i++)await Task.Delay(50);
            var observed=primary.GetRequiredService<TelegramRuntime>().Read();
            Check(observed.Estado=="Simulado" && observed.ReceptorActivo && observed.CredencialesValidadas && observed.UltimoPollingUtc!=null,"Receptor solo operativo tras getMe y getUpdates correctos; simulado nunca se etiqueta real");
            var second=new Probe("OK");await using var duplicate=Provider(connection,new TelegramOptions {Mode="Polling",Token="falso-solo-simulacion",Simulado=true},second);
            var other=duplicate.GetRequiredService<TelegramWorker>();await other.StartAsync(CancellationToken.None);
            try {
                for(int i=0;i<80 && duplicate.GetRequiredService<TelegramRuntime>().Read().Estado!="ConflictoReceptor";i++)await Task.Delay(50);
                Check(duplicate.GetRequiredService<TelegramRuntime>().Read().Estado=="ConflictoReceptor" && second.Polls==0,"Segundo receptor local bloqueado para el mismo bot antes de getUpdates");
            } finally {await other.StopAsync(CancellationToken.None);other.Dispose();}
        } finally {await receiver.StopAsync(CancellationToken.None);receiver.Dispose();}
        return checks;
    }
}
