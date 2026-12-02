using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Crm.Domain;

public sealed partial class WebhookSubscription : Entity, IAccountScoped
{
    public const string AllEvents = "*";
    public const int UrlMaxLength = 2000;
    private const string SecretPrefix = "whsec_";
    private const int SecretRandomBytes = 32;

    private WebhookSubscription() { }

    public long AccountId { get; private set; }
    public string Url { get; private set; } = null!;
    public List<string> EventTypes { get; private set; } = [];

    // Se guarda en claro, a diferencia de las API keys: para firmar cada envío hay que poder leerlo.
    public string Secret { get; private set; } = null!;
    public bool Active { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static WebhookSubscription Create(long accountId, string url, IEnumerable<string>? eventTypes)
    {
        if (accountId <= 0)
            throw new DomainException("La suscripción debe pertenecer a una cuenta.");

        return new WebhookSubscription
        {
            AccountId = accountId,
            Url = ValidateUrl(url),
            EventTypes = NormalizeEventTypes(eventTypes),
            Secret = SecretPrefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(SecretRandomBytes)),
            Active = true,
            CreatedAt = DateTimeOffset.UtcNow
        };
    }

    public bool Matches(string eventType) =>
        Active && (EventTypes.Contains(AllEvents) || EventTypes.Contains(eventType));

    // Desactivar y no borrar: las entregas ya registradas siguen apuntando a la suscripción
    // y explican a quién se intentó avisar.
    public void Deactivate() => Active = false;

    // Solo HTTPS desde ya, aunque todavía no se envíe nada: el cuerpo lleva datos de clientes
    // y es más fácil rechazar http ahora que migrar suscripciones inseguras después.
    private static string ValidateUrl(string? url)
    {
        var trimmed = url?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > UrlMaxLength
            || !Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || string.IsNullOrEmpty(uri.Host))
            throw new DomainException($"La URL debe ser absoluta, usar https y tener como máximo {UrlMaxLength} caracteres.");
        return trimmed;
    }

    private static List<string> NormalizeEventTypes(IEnumerable<string>? eventTypes)
    {
        var normalized = (eventTypes ?? [])
            .Select(t => t?.Trim().ToLowerInvariant() ?? "")
            .Distinct()
            .ToList();

        if (normalized.Count == 0)
            throw new DomainException("La suscripción debe indicar al menos un tipo de evento, o * para todos.");
        foreach (var type in normalized)
            if (type != AllEvents && (type.Length > TimelineEvent.TypeMaxLength || !EventTypeFormat().IsMatch(type)))
                throw new DomainException($"El tipo de evento '{type}' no es válido: usa el formato área.acción (por ejemplo customer.created) o *.");
        return normalized;
    }

    [GeneratedRegex(@"^[a-z_]+\.[a-z_]+$")]
    private static partial Regex EventTypeFormat();
}
