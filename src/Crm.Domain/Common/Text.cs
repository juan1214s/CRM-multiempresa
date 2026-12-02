namespace Crm.Domain;

// Reglas de texto repetidas en varias entidades: un solo lugar para el recorte y los límites,
// y un mensaje de error que nombra el campo como lo ve quien llama a la API.
internal static class Text
{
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

    private static string CheckLength(string value, string field, int maxLength) =>
        value.Length <= maxLength
            ? value
            : throw new DomainException($"El campo {field} admite como máximo {maxLength} caracteres.");
}
