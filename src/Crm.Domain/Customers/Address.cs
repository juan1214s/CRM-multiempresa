namespace Crm.Domain;

// Solo se crea y se modifica a través de Customer: la regla "una dirección por defecto
// por tipo" necesita ver todas las direcciones del cliente a la vez.
public sealed class Address : Entity
{
    private Address() { }

    public long CustomerId { get; private set; }
    public AddressType Type { get; private set; }
    public string Line1 { get; private set; } = null!;
    public string? Line2 { get; private set; }
    public string City { get; private set; } = null!;
    public string? State { get; private set; }
    public string? PostalCode { get; private set; }
    public string Country { get; private set; } = null!;
    public bool IsDefault { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    internal static Address Create(
        AddressType type, string line1, string? line2, string city,
        string? state, string? postalCode, string country, bool isDefault)
    {
        if (!Enum.IsDefined(type))
            throw new DomainException("El tipo de dirección debe ser shipping o billing.");

        var normalizedCountry = country?.Trim().ToUpperInvariant();
        if (normalizedCountry is not { Length: 2 } || !normalizedCountry.All(char.IsAsciiLetterUpper))
            throw new DomainException("El país debe ser un código ISO 3166 de 2 letras (por ejemplo CO).");

        return new Address
        {
            Type = type,
            Line1 = Text.Required(line1, "line1", 200),
            Line2 = Text.Optional(line2, "line2", 200),
            City = Text.Required(city, "city", 100),
            State = Text.Optional(state, "state", 100),
            PostalCode = Text.Optional(postalCode, "postalCode", 20),
            Country = normalizedCountry,
            IsDefault = isDefault,
            CreatedAt = DateTimeOffset.UtcNow
        };
    }

    internal void ClearDefault() => IsDefault = false;
}
