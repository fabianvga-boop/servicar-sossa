using System.Text.RegularExpressions;
using ServicarSossa.Domain.Enums;

namespace ServicarSossa.Application.Common;

/// <summary>
/// Formatos de los datos que se cargan a mano y que antes no se controlaban:
/// el documento del cliente y los teléfonos. Vive acá para que el alta y la
/// edición apliquen exactamente la misma regla.
/// </summary>
public static partial class Formatos
{
    /// <summary>Cédula de identidad: 5 a 10 dígitos, con complemento opcional (1234567-1K).</summary>
    [GeneratedRegex(@"^\d{5,10}(-[0-9A-Z]{1,2})?$")]
    private static partial Regex Ci();

    /// <summary>NIT: 7 a 15 dígitos, sin letras ni separadores.</summary>
    [GeneratedRegex(@"^\d{7,15}$")]
    private static partial Regex Nit();

    /// <summary>DNI argentino: 7 u 8 dígitos.</summary>
    [GeneratedRegex(@"^\d{7,8}$")]
    private static partial Regex Dni();

    /// <summary>
    /// Placa de Bolivia: 4 números y 3 letras (1234ABC). Se aceptan también las
    /// antiguas de 3 números (123ABC), que siguen circulando.
    /// </summary>
    [GeneratedRegex(@"^\d{3,4}[A-Z]{3}$")]
    private static partial Regex PlacaBolivia();

    /// <summary>
    /// Placa de Argentina, en sus cuatro formatos vigentes:
    /// auto Mercosur AB123CD, auto anterior ABC123, moto Mercosur A123BCD y
    /// moto anterior 123BCD.
    /// </summary>
    [GeneratedRegex(@"^([A-Z]{2}\d{3}[A-Z]{2}|[A-Z]{3}\d{3}|[A-Z]\d{3}[A-Z]{3}|\d{3}[A-Z]{3})$")]
    private static partial Regex PlacaArgentina();

    public const string MensajePlacaBolivia =
        "La placa de Bolivia son 4 números y 3 letras (1234ABC); las antiguas, 3 números y 3 letras (123ABC).";

    public const string MensajePlacaArgentina =
        "La placa de Argentina es AB123CD (Mercosur) o ABC123 (anterior a 2016); en motos, A123BCD o 123BCD.";

    /// <summary>Deja la placa como se guarda: en mayúsculas y sin separadores.</summary>
    public static string NormalizarPlaca(string? valor) =>
        new string((valor ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    /// <summary>Valida la placa según el país. Devuelve null si está bien.</summary>
    public static string? ErrorPlaca(PaisPlaca pais, string? valor)
    {
        var v = NormalizarPlaca(valor);
        if (v.Length == 0) return "La placa es obligatoria.";
        return pais switch
        {
            PaisPlaca.Argentina when !PlacaArgentina().IsMatch(v) => MensajePlacaArgentina,
            PaisPlaca.Bolivia when !PlacaBolivia().IsMatch(v) => MensajePlacaBolivia,
            _ => null
        };
    }

    /// <summary>Número de Bolivia: 8 dígitos, celular con 6 o 7 y fijo con 2, 3 o 4.</summary>
    [GeneratedRegex(@"^[2-46-7]\d{7}$")]
    private static partial Regex TelefonoBolivia();

    /// <summary>Número de Argentina sin su prefijo: 10 u 11 dígitos (el 9 de los celulares).</summary>
    [GeneratedRegex(@"^9?\d{10}$")]
    private static partial Regex TelefonoArgentina();

    public const string MensajeTelefonoBolivia =
        "El número de Bolivia debe tener 8 dígitos: celular que empiece con 6 o 7, o fijo con 2, 3 o 4.";

    public const string MensajeTelefonoArgentina =
        "El número de Argentina debe tener 10 u 11 dígitos, sin el 0 inicial (por ejemplo, +54 9 3751 234567).";

    /// <summary>
    /// Valida el teléfono ya normalizado. Bermejo es frontera: los números de
    /// Bolivia se guardan con sus 8 dígitos, como siempre, y los de Argentina
    /// con el prefijo +54 adelante, que es lo que los distingue.
    /// Devuelve null si está bien o si el campo viene vacío, porque es opcional.
    /// </summary>
    public static string? ErrorTelefono(string? valor)
    {
        var v = NormalizarTelefono(valor);
        if (v is null) return null;
        if (v.StartsWith("+54", StringComparison.Ordinal))
            return TelefonoArgentina().IsMatch(v[3..]) ? null : MensajeTelefonoArgentina;
        return TelefonoBolivia().IsMatch(v) ? null : MensajeTelefonoBolivia;
    }

    /// <summary>Valida el documento según sea CI o NIT. Devuelve null si está bien.</summary>
    public static string? ErrorDocumento(TipoDocumento tipo, string? valor)
    {
        var v = (valor ?? string.Empty).Trim().ToUpperInvariant();
        if (v.Length == 0) return "El CI/NIT es obligatorio.";
        return tipo switch
        {
            TipoDocumento.CI when !Ci().IsMatch(v)
                => "La cédula de identidad debe tener de 5 a 10 dígitos, con complemento opcional (1234567-1K).",
            TipoDocumento.NIT when !Nit().IsMatch(v)
                => "El NIT debe tener de 7 a 15 dígitos, sin letras ni espacios.",
            TipoDocumento.DNI when !Dni().IsMatch(v)
                => "El DNI de Argentina debe tener 7 u 8 dígitos, sin puntos.",
            _ => null
        };
    }

    /// <summary>Deja el documento como se guarda: sin espacios y en mayúsculas.</summary>
    public static string NormalizarDocumento(string valor) =>
        valor.Trim().Replace(" ", string.Empty).ToUpperInvariant();

    /// <summary>
    /// Deja el teléfono como se guarda: sin espacios, guiones ni paréntesis, y
    /// sin el prefijo de Bolivia, que es el que se da por supuesto.
    /// </summary>
    public static string? NormalizarTelefono(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor)) return null;
        var v = new string(valor.Where(c => char.IsDigit(c) || c == '+').ToArray());
        if (v.StartsWith("+591", StringComparison.Ordinal)) v = v[4..];
        else if (v.StartsWith("591", StringComparison.Ordinal) && v.Length == 11) v = v[3..];
        return v.Length == 0 ? null : v;
    }
}
