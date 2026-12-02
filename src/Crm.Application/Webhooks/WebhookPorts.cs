using Crm.Domain;

namespace Crm.Application;

public interface IWebhookSubscriptionRepository
{
    void Add(WebhookSubscription subscription);
    Task<WebhookSubscription?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WebhookSubscription>> ListAsync(CancellationToken cancellationToken = default);
}

public interface IWebhookDeliveryRepository
{
    // De la cuenta actual, para la API.
    Task<IReadOnlyList<WebhookDelivery>> ListAsync(WebhookDeliveryStatus? status, int take, CancellationToken cancellationToken = default);

    // De todas las cuentas: el despachador es un proceso del sistema, no actúa en nombre de una empresa.
    // Trae el evento y la suscripción, y solo de suscripciones activas.
    Task<IReadOnlyList<WebhookDelivery>> GetDueAsync(DateTimeOffset now, int batchSize, CancellationToken cancellationToken = default);
}

// Strategy: hoy HMAC-SHA256; si mañana un receptor exige otro esquema, se cambia la implementación.
public interface IWebhookSigner
{
    string HeaderName { get; }
    string Sign(string secret, string body, DateTimeOffset timestamp);
    bool Verify(string secret, string body, string? signatureHeader, DateTimeOffset now, TimeSpan tolerance);
}

// Adapter: aísla al despachador de cómo se hace el envío (log hoy, HTTP mañana).
public interface IWebhookSender
{
    Task<WebhookSendResult> SendAsync(WebhookRequest request, CancellationToken cancellationToken = default);
}

public sealed record WebhookRequest(long DeliveryId, string Url, string EventType, string Body, string SignatureHeaderName, string Signature);

public sealed record WebhookSendResult(bool Success, int? StatusCode, string? ResponseBody);
