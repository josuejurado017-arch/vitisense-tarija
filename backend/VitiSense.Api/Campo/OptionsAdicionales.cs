namespace VitiSense.Api.Campo;

/// <summary>
/// En produccion la ingesta exige X-Gateway-ApiKey y comprueba que el nodo
/// pertenezca al arbol del gateway autenticado. El modo local de demostracion
/// puede relajarse de forma explicita en appsettings.Development.json.
/// </summary>
public class DispositivosOptions
{
    public bool ExigirApiKey { get; set; } = true;
}

/// <summary>
/// Solo el simulador autorizado puede generar lecturas de demostracion.
/// Desactivado por defecto; se habilita explicitamente en el entorno local.
/// </summary>
public class ModoDemoOptions
{
    public bool Habilitado { get; set; }
}
