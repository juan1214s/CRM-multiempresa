namespace Crm.Domain;

public enum WebhookDeliveryStatus
{
    Pending,
    Delivered,
    Failed
}

// Un intento de aviso de un evento a una suscripción. Nace pendiente dentro de la misma
// transacción que el evento (outbox) y el despachador la va marcando.
public sealed class WebhookDelivery : Entity
{
    public const int MaxAttempts = 6;
    public const int ResponseBodyMaxLength = 500;

    // Espera antes del intento 2, 3, 4, 5 y 6. Crece para no castigar a un receptor caído
    // y para darle tiempo a recuperarse; en total, unas 15 horas antes de rendirse.
    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(2), TimeSpan.FromHours(12)
    ];

    private WebhookDelivery() { }

    public long EventId { get; private set; }
    public TimelineEvent Event { get; private set; } = null!;
    public long SubscriptionId { get; private set; }
    public WebhookSubscription Subscription { get; private set; } = null!;
    public WebhookDeliveryStatus Status { get; private set; }
    public int Attempt { get; private set; }
    public int? ResponseCode { get; private set; }
    public string? ResponseBody { get; private set; }
    public DateTimeOffset? AttemptedAt { get; private set; }
    public DateTimeOffset? NextRetryAt { get; private set; }

    // Reserva temporal: hasta esta hora ningún otro proceso la reclama. La pone el reclamo en una sola
    // sentencia SQL (no pasa por la entidad) y la limpia el resultado del intento. Si el proceso que la
    // reservó muere antes de marcarla, la reserva vence y otro la retoma.
    public DateTimeOffset? LockedUntil { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    // Recibe el evento y no su Id: se crea en el mismo guardado que el evento,
    // cuando este todavía no tiene Id, y EF enlaza la FK al insertar.
    public static WebhookDelivery Create(TimelineEvent timelineEvent, WebhookSubscription subscription, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(timelineEvent);
        ArgumentNullException.ThrowIfNull(subscription);
        if (timelineEvent.AccountId != subscription.AccountId)
            throw new DomainException("El evento y la suscripción son de cuentas distintas.");

        return new WebhookDelivery
        {
            Event = timelineEvent,
            Subscription = subscription,
            SubscriptionId = subscription.Id,
            Status = WebhookDeliveryStatus.Pending,
            NextRetryAt = now,
            CreatedAt = now
        };
    }

    // Si todavía toca intentarla. Quien entrega lo comprueba antes de enviar: un aviso repetido
    // (SQS entrega al menos una vez, o dos procesos con el mismo id) encuentra la entrega ya resuelta
    // o con el siguiente intento en el futuro, y no se envía dos veces.
    public bool IsDue(DateTimeOffset now) =>
        Status == WebhookDeliveryStatus.Pending && NextRetryAt is { } next && next <= now;

    public void MarkDelivered(int statusCode, string? responseBody, DateTimeOffset now)
    {
        EnsurePending();
        Attempt++;
        Status = WebhookDeliveryStatus.Delivered;
        Record(statusCode, responseBody, now);
        NextRetryAt = null;
    }

    public void MarkFailed(int? statusCode, string? responseBody, DateTimeOffset now)
    {
        EnsurePending();
        Attempt++;
        Record(statusCode, responseBody, now);

        if (Attempt >= MaxAttempts)
        {
            Status = WebhookDeliveryStatus.Failed;
            NextRetryAt = null;
        }
        else
        {
            NextRetryAt = now + RetryDelays[Attempt - 1];
        }
    }

    private void EnsurePending()
    {
        if (Status != WebhookDeliveryStatus.Pending)
            throw new DomainException("Solo se puede intentar una entrega pendiente.");
    }

    private void Record(int? statusCode, string? responseBody, DateTimeOffset now)
    {
        LockedUntil = null;
        ResponseCode = statusCode;
        // Se corta y no se rechaza: la respuesta del receptor no es culpa de nadie aquí,
        // y lo que interesa para depurar son los primeros caracteres.
        ResponseBody = responseBody is { Length: > ResponseBodyMaxLength } ? responseBody[..ResponseBodyMaxLength] : responseBody;
        AttemptedAt = now;
    }
}
