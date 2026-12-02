namespace Crm.Domain;

// Inmutable a propósito: es el historial de lo que pasó, y más adelante la bandeja de salida
// de los webhooks. Si una fila se pudiera editar, ninguno de los dos sería confiable.
public sealed class TimelineEvent : Entity, IAccountScoped
{
    public const int TypeMaxLength = 60;

    private TimelineEvent() { }

    public long AccountId { get; private set; }
    public long? CustomerId { get; private set; }
    public string Type { get; private set; } = null!;
    public string Payload { get; private set; } = null!;
    public DateTimeOffset CreatedAt { get; private set; }

    public static TimelineEvent Create(long accountId, long? customerId, string type, string payloadJson)
    {
        if (accountId <= 0)
            throw new DomainException("El evento debe pertenecer a una cuenta.");
        if (string.IsNullOrWhiteSpace(type) || type.Length > TypeMaxLength)
            throw new DomainException($"El tipo de evento debe tener de 1 a {TypeMaxLength} caracteres.");
        if (string.IsNullOrWhiteSpace(payloadJson))
            throw new DomainException("El payload del evento es obligatorio.");

        return new TimelineEvent
        {
            AccountId = accountId,
            CustomerId = customerId,
            Type = type,
            Payload = payloadJson,
            CreatedAt = DateTimeOffset.UtcNow
        };
    }
}
