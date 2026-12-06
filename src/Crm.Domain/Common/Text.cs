using System.Text.RegularExpressions;

namespace Crm.Domain;

// Reglas de texto repetidas en varias entidades: un solo lugar para el recorte y los límites,
// y un mensaje de error que nombra el campo como lo ve quien llama a la API.
internal static partial class Text
{
    public const int EmailMaxLength = 320;

    public static string Required(string? value, string field, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new DomainException($"El campo {field} es obligatorio.");
        return CheckLength(trimmed, field, maxLength);
    }

    public static string? Optional(string? value, string field, int maxLength)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : CheckLength(trimmed, field, maxLength);
    }

    // La comparten clientes y usuarios: el mismo email debe valer (o no) en los dos.
    public static string Email(string? email)
    {
        var normalized = email?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalized))
            throw new DomainException("El email es obligatorio.");
        if (normalized.Length > EmailMaxLength)
            throw new DomainException($"El email admite como máximo {EmailMaxLength} caracteres.");
        if (!EmailFormat().IsMatch(normalized))
            throw new DomainException("El email no tiene un formato válido.");
        return normalized;
    }

    private static string CheckLength(string value, string field, int maxLength) =>
        value.Length <= maxLength
            ? value
            : throw new DomainException($"El campo {field} admite como máximo {maxLength} caracteres.");

    // Deliberadamente simple: una regex "completa" del RFC 5322 rechaza emails reales y
    // acepta basura. La única validación definitiva es enviar un correo.
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailFormat();
}
