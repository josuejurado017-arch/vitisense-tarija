using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace VitiSense.Api.Campo;

public class TelegramOptions
{
    public string Token { get; set; } = "";
    public string BotUsername { get; set; } = "";
    public string Mode { get; set; } = "Disabled";
    public string WebhookSecret { get; set; } = "";
    public string PublicWebUrl { get; set; } = "";
    public int InvitationMinutes { get; set; } = 30;
    /// <summary>Solo pruebas locales: sustituye el transporte por uno que nunca llama a Telegram.</summary>
    public bool Simulado { get; set; }
    public bool Enabled => !string.IsNullOrWhiteSpace(Token) && Mode is "Polling" or "Webhook";
    public bool PublicUrlValid => Uri.TryCreate(PublicWebUrl, UriKind.Absolute, out var u)
        && u.Scheme == "https" && !u.IsLoopback && u.Host != "0.0.0.0";
}
public class CampoException(string message, int status = 400) : Exception(message) { public int Status { get; } = status; }
public static partial class CampoValidation
{
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public static string NormalizePhone(string value)
    {
        var number = Regex.Replace(value.Trim(), @"[\s()\-]", "");
        if (number.StartsWith("00")) number = "+" + number[2..];
        if (Regex.IsMatch(number, @"^[67]\d{7}$")) number = "+591" + number;
        if (!Regex.IsMatch(number, @"^\+[1-9]\d{7,14}$") || (number.StartsWith("+591") && !Regex.IsMatch(number, @"^\+591[67]\d{7}$")))
            throw new CampoException("Ingresa un celular internacional valido. En Bolivia: +591 y ocho digitos, comenzando en 6 o 7.");
        return number;
    }
    public static decimal Quantity(string value)
    {
        // Sin separador de miles; se permiten coma o punto decimal, nunca ambos.
        if (!Regex.IsMatch(value.Trim(), @"^\d{1,9}([,.]\d{1,3})?$"))
            throw new CampoException("Escribe una cantidad sin separadores de miles, por ejemplo 2 o 2,5 (maximo tres decimales).");
        var result = decimal.Parse(value.Trim().Replace(',', '.'), CultureInfo.InvariantCulture);
        if (result <= 0) throw new CampoException("La cantidad debe ser mayor que cero.");
        return result;
    }
    public static void Text(string? value, int max = 2000)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > max) throw new CampoException($"Escribe un texto de 1 a {max} caracteres.");
    }
}
