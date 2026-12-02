namespace Crm.Domain;

// Recibe funciones y no valores: un aggregate recién creado todavía no tiene Id
// cuando levanta el evento, así que el payload se calcula después del primer guardado.
public sealed class DomainEvent
{
    private readonly Func<object> _payload;
    private readonly Func<long?> _customerId;

    public DomainEvent(string type, Func<object> payload, Func<long?>? customerId = null)
    {
        if (string.IsNullOrWhiteSpace(type))
            throw new ArgumentException("El tipo de evento es obligatorio.", nameof(type));

        Type = type;
        _payload = payload;
        _customerId = customerId ?? (() => null);
    }

    public string Type { get; }
    public object Payload => _payload();
    public long? CustomerId => _customerId();
}
