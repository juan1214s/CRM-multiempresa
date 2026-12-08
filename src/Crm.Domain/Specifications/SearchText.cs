using System.Text.RegularExpressions;

namespace Crm.Domain;

// Normaliza lo que llega en un filtro de búsqueda: recorta, exige que no quede vacío y limita
// el largo, con un mensaje que nombra el parámetro tal como lo escribe quien llama a la API.
public static partial class SearchText
{
    // Para búsquedas parciales: más largo que esto ya no es "buscar", y un texto enorme
    // solo serviría para hacer trabajar a la base.
    public const int ContainsMaxLength = 100;

    public static string Exact(string? value, string field, int maxLength) => Check(value?.Trim(), field, maxLength);

    // En minúsculas: se compara contra ToLower() de la columna, o contra el email, que ya se guarda así.
    public static string Contains(string? value, string field) =>
        Check(value?.Trim().ToLowerInvariant(), field, ContainsMaxLength);

    // Solo los dígitos: "300 123", "300-123" y "(300) 123" buscan lo mismo.
    public static string Digits(string? value, string field)
    {
        var digits = NonDigits().Replace(Check(value?.Trim(), field, ContainsMaxLength), "");
        return digits.Length > 0
            ? digits
            : throw new DomainException($"El filtro {field} debe tener al menos un dígito.");
    }

    private static string Check(string? value, string field, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
            throw new DomainException($"El filtro {field} no puede estar vacío.");
        if (value.Length > maxLength)
            throw new DomainException($"El filtro {field} admite como máximo {maxLength} caracteres.");
        return value;
    }

    [GeneratedRegex("[^0-9]")]
    public static partial Regex NonDigits();
}
