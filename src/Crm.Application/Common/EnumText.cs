using Crm.Domain;

namespace Crm.Application;

// Los enums viajan por la API como texto en minúsculas ("active", "open"), igual que en la base.
internal static class EnumText
{
    public static string ToText<TEnum>(TEnum value) where TEnum : struct, Enum =>
        value.ToString().ToLowerInvariant();

    // Rechaza números ("0", "1"): Enum.TryParse los aceptaría y "status=1" filtraría por el segundo valor.
    public static TEnum Parse<TEnum>(string? text, string error) where TEnum : struct, Enum =>
        !int.TryParse(text, out _) && Enum.TryParse<TEnum>(text?.Trim(), ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : throw new DomainException(error);
}
