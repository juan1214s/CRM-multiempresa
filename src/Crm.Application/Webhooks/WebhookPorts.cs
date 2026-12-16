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

    // De todas las cuentas: reclamar y entregar son procesos del sistema, no actúan en nombre de una empresa.

    // Reserva hasta batchSize entregas pendientes y vencidas, de suscripciones activas y sin una reserva
    // vigente, poniéndoles locked_until = now + lease, y devuelve sus ids. Es atómico: dos procesos que
    // reclaman a la vez reciben conjuntos distintos.
    Task<IReadOnlyList<long>> ClaimDueAsync(DateTimeOffset now, int batchSize, TimeSpan lease, CancellationToken cancellationToken = default);

    // Una entrega con su evento y su suscripción, para enviarla. null si no existe.
    Task<WebhookDelivery?> GetForDeliveryAsync(long id, CancellationToken cancellationToken = default);
}

// Strategy/Adapter: cómo llegan los ids reclamados a quien los entrega. En memoria, dentro del mismo
// proceso (local y versión económica), o por una cola externa como SQS (producción). Reclamar y entregar
// no cambian: solo cambia esta pieza.
public interface IWebhookQueue
{
    Task EnqueueAsync(IReadOnlyList<long> deliveryIds, CancellationToken cancellationToken = default);
}

// Strategy: hoy HMAC-SHA256; si mañana un receptor exige otro esquema, se cambia la implementación.
public interface IWebhookSigner
{
    string HeaderName { get; }
    string Sign(string secret, string body, DateTimeOffset timestamp);
    bool Verify(string secret, string body, string? signatureHeader, DateTimeOffset now, TimeSpan tolerance);
}

// Adapter: aísla a quien entrega de cómo se hace el envío (HTTP con HttpWebhookSender).
public interface IWebhookSender
{
    Task<WebhookSendResult> SendAsync(WebhookRequest request, CancellationToken cancellationToken = default);
}

// EventId viaja aparte del cuerpo para la cabecera X-Webhook-Id: el receptor descarta duplicados sin parsear.
public sealed record WebhookRequest(long DeliveryId, long EventId, string Url, string EventType, string Body, string SignatureHeaderName, string Signature);

public sealed record WebhookSendResult(bool Success, int? StatusCode, string? ResponseBody);

// El destino resolvió a una IP que no se permite (loopback, red privada, metadata de la nube...).
// La lanza el sender antes de conectar; quien entrega la registra como evento de seguridad.
public sealed class WebhookDestinationBlockedException(string host, string reason)
    : Exception($"Destino bloqueado: {host} ({reason}).")
{
    public string Host { get; } = host;
    public string Reason { get; } = reason;
}
