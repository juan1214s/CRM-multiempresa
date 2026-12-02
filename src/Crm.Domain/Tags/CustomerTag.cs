namespace Crm.Domain;

// Tabla de unión con clave compuesta (customer_id, tag_id): no hereda de Entity porque no tiene Id propio.
public sealed class CustomerTag
{
    private CustomerTag() { }

    public long CustomerId { get; private set; }
    public long TagId { get; private set; }
    public Tag Tag { get; private set; } = null!;
    public DateTimeOffset CreatedAt { get; private set; }

    internal static CustomerTag Create(Tag tag) => new()
    {
        Tag = tag,
        TagId = tag.Id,
        CreatedAt = DateTimeOffset.UtcNow
    };
}
