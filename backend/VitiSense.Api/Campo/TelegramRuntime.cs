using Microsoft.Extensions.Configuration;

namespace VitiSense.Api.Campo;

public sealed record TelegramRuntimeSnapshot(string Estado, string Diagnostico, bool CredencialesValidadas,
    bool ReceptorActivo, bool Simulado, DateTime? UltimoPollingUtc, DateTime? UltimoMensajeUtc, DateTime ActualizadoUtc);

// Estado observado, no deducido de la mera presencia de un token. Nunca guarda credenciales.
public sealed class TelegramRuntime
{
    private TelegramRuntimeSnapshot current = new("Iniciando", "Comprobando configuracion de Telegram.", false, false, false, null, null, DateTime.UtcNow);
    private readonly object sync = new();
    public void Set(string estado, string message, bool valid = false, bool receiver = false, bool simulated = false)
    {
        lock(sync) current = current with { Estado=estado, Diagnostico=message, CredencialesValidadas=valid,
            ReceptorActivo=receiver, Simulado=simulated, ActualizadoUtc=DateTime.UtcNow };
    }
    public void Poll(bool simulated, bool received)
    {
        lock(sync) current = current with { Estado=simulated?"Simulado":"Conectado", Diagnostico=simulated?
            "Receptor simulado operativo; no hay conexion con Telegram real.":"Conectado a Telegram; long polling operativo.",
            CredencialesValidadas=true, ReceptorActivo=true, Simulado=simulated, UltimoPollingUtc=DateTime.UtcNow,
            UltimoMensajeUtc=received?DateTime.UtcNow:current.UltimoMensajeUtc, ActualizadoUtc=DateTime.UtcNow };
    }
    public TelegramRuntimeSnapshot Read()
    {
        lock(sync) return current.ReceptorActivo && current.UltimoPollingUtc < DateTime.UtcNow.AddSeconds(-60)
            ? current with { Estado="ErrorConexion", Diagnostico="El receptor no confirma polling reciente.", ReceptorActivo=false } : current;
    }
    public static object Source(IConfiguration config, string key)
    {
        var root = config as IConfigurationRoot;
        var provider = root?.Providers.Reverse().FirstOrDefault(p => p.TryGet(key,out _));
        // Solo tipo y archivo relativo; nunca GetDebugView ni valor del token.
        var source = provider is FileConfigurationProvider file ? file.Source.Path : provider?.GetType().Name;
        return new { configurado=!string.IsNullOrWhiteSpace(config[key]), fuente=source ?? "No configurado" };
    }
}
