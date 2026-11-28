namespace VitiSense.Api.Services;

/// <summary>
/// Indices agronomicos calculables solo con los sensores reales del nodo: temperatura y humedad
/// del aire y humedad del suelo. Son indicadores de condiciones favorables (no diagnostico de plaga).
/// </summary>
public static class AgroRiesgos
{
    public const double UmbralAltoPct = 75.0;
    public const double TempHeladaC = 2.0;
    public const double TempCalorC = 35.0;
    public const double TempBaseGradosDia = 10.0;

    /// <summary>Mildiu (Plasmopara viticola): misma formula del Copiloto, acotada a 0..95.</summary>
    public static double Mildiu(double tempAire, double humAire, double humSuelo)
        => Math.Clamp(IaAgronomicaService.ScoreMildiu(tempAire, humAire, humSuelo, false), 0, 95);

    /// <summary>Oidio (Erysiphe necator): optimo 20-27 C con humedad relativa moderada (40-70 %).</summary>
    public static double Oidio(double tempAire, double humAire)
    {
        double t = tempAire is >= 20 and <= 27 ? 55 : tempAire is >= 15 and <= 30 ? 30 : 5;
        double h = humAire is >= 40 and <= 70 ? 40 : humAire is > 70 and <= 85 ? 22 : 5;
        return Math.Clamp(t + h, 0, 95);
    }

    /// <summary>Botrytis (Botrytis cinerea): 15-25 C con humedad relativa muy alta (>= 90 %).</summary>
    public static double Botrytis(double tempAire, double humAire, double humSuelo)
    {
        double t = tempAire is >= 15 and <= 25 ? 40 : tempAire is >= 10 and <= 30 ? 20 : 3;
        double h = humAire >= 90 ? 50 : humAire >= 80 ? 32 : humAire >= 70 ? 15 : 2;
        double s = humSuelo >= 75 ? 5 : 0;
        return Math.Clamp(t + h + s, 0, 95);
    }

    /// <summary>Grados-dia (base 10 C) aportados por un intervalo de la duracion indicada.</summary>
    public static double GradosDia(double tempAire, TimeSpan duracion)
        => Math.Max(0, tempAire - TempBaseGradosDia) * duracion.TotalDays;
}
