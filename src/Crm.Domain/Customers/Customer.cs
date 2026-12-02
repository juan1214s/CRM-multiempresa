using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Crm.Domain;

public sealed partial class Customer : AggregateRoot, IAccountScoped
{
    public const int EmailMaxLength = 320;
    public const int NameMaxLength = 100;
    public const int PhoneMaxLength = 30;
    public const int TrackingMaxKeys = 20;
    public const int TrackingKeyMaxLength = 50;
    public const int TrackingValueMaxLength = 500;

    private readonly List<Address> _addresses = [];
    private readonly List<CustomerTag> _tags = [];

    private Customer() { }

    public long AccountId { get; private set; }
    public string Email { get; private set; } = null!;
    public string? FirstName { get; private set; }
    public string? LastName { get; private set; }
    public string? Phone { get; private set; }
    public CustomerStatus Status { get; private set; }
    public string TrackingJson { get; private set; } = "{}";
    public DateTimeOffset? DeletedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<Address> Addresses => _addresses;
    public IReadOnlyCollection<CustomerTag> Tags => _tags;

    // Se guarda como texto jsonb y se expone como diccionario: así EF no necesita
    // un tipo especial y el dominio sigue trabajando con claves y valores.
    [NotMapped]
    public IReadOnlyDictionary<string, string> Tracking =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(TrackingJson) ?? [];

    public static Customer Create(
        long accountId, string email, string? firstName, string? lastName, string? phone,
        IReadOnlyDictionary<string, string>? tracking = null)
    {
        if (accountId <= 0)
            throw new DomainException("El cliente debe pertenecer a una cuenta.");

        var now = DateTimeOffset.UtcNow;
        var customer = new Customer
        {
            AccountId = accountId,
            Email = NormalizeEmail(email),
            FirstName = Text.Optional(firstName, "firstName", NameMaxLength),
            LastName = Text.Optional(lastName, "lastName", NameMaxLength),
            Phone = Text.Optional(phone, "phone", PhoneMaxLength),
            Status = CustomerStatus.Active,
            TrackingJson = SerializeTracking(tracking),
            CreatedAt = now,
            UpdatedAt = now
        };

        customer.Raise(new DomainEvent("customer.created",
            () => new { customer.Email, customer.FirstName, customer.LastName },
            () => customer.Id));
        return customer;
    }

    public void UpdateProfile(string? firstName, string? lastName, string? phone)
    {
        var newFirst = Text.Optional(firstName, "firstName", NameMaxLength);
        var newLast = Text.Optional(lastName, "lastName", NameMaxLength);
        var newPhone = Text.Optional(phone, "phone", PhoneMaxLength);

        if (newFirst == FirstName && newLast == LastName && newPhone == Phone)
            return;

        var before = new { FirstName, LastName, Phone };
        FirstName = newFirst;
        LastName = newLast;
        Phone = newPhone;
        Touch();
        Raise(new DomainEvent("customer.updated",
            () => new { before, after = new { FirstName, LastName, Phone } },
            () => Id));
    }

    public void ReplaceTracking(IReadOnlyDictionary<string, string>? tracking)
    {
        var json = SerializeTracking(tracking);
        // Se compara contra el tracking actual serializado de nuevo y no contra TrackingJson:
        // Postgres devuelve el jsonb con su propio formato (espacios, orden), y el texto no coincidiría.
        if (json == SerializeTracking(Tracking))
            return;

        TrackingJson = json;
        Touch();
        Raise(new DomainEvent("customer.tracking_updated", () => new { tracking = Tracking }, () => Id));
    }

    public Address AddAddress(
        AddressType type, string line1, string? line2, string city,
        string? state, string? postalCode, string country, bool isDefault)
    {
        var address = Address.Create(type, line1, line2, city, state, postalCode, country, isDefault);

        if (address.IsDefault)
            foreach (var other in _addresses.Where(a => a.Type == type && a.IsDefault))
                other.ClearDefault();

        _addresses.Add(address);
        Touch();
        Raise(new DomainEvent("customer.address_added",
            () => new { addressId = address.Id, type = address.Type.ToString().ToLowerInvariant(), address.City, address.Country, address.IsDefault },
            () => Id));
        return address;
    }

    public void Delete()
    {
        if (DeletedAt is not null)
            return;

        DeletedAt = DateTimeOffset.UtcNow;
        Touch();
        Raise(new DomainEvent("customer.deleted", () => new { Email }, () => Id));
    }

    private void Touch() => UpdatedAt = DateTimeOffset.UtcNow;

    public static string NormalizeEmail(string? email)
    {
        var normalized = email?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalized))
            throw new DomainException("El email es obligatorio.");
        if (normalized.Length > EmailMaxLength)
            throw new DomainException($"El email admite como máximo {EmailMaxLength} caracteres.");
        if (!EmailFormat().IsMatch(normalized))
            throw new DomainException("El email no tiene un formato válido.");
        return normalized;
    }

    private static string SerializeTracking(IReadOnlyDictionary<string, string>? tracking)
    {
        if (tracking is null || tracking.Count == 0)
            return "{}";
        if (tracking.Count > TrackingMaxKeys)
            throw new DomainException($"El tracking admite como máximo {TrackingMaxKeys} claves.");

        // Ordenadas para que el mismo contenido dé siempre el mismo texto y
        // ReplaceTracking pueda detectar que no cambió nada.
        var clean = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (rawKey, rawValue) in tracking)
        {
            var key = rawKey?.Trim();
            if (string.IsNullOrEmpty(key) || key.Length > TrackingKeyMaxLength)
                throw new DomainException($"Cada clave de tracking debe tener de 1 a {TrackingKeyMaxLength} caracteres.");
            var value = rawValue ?? "";
            if (value.Length > TrackingValueMaxLength)
                throw new DomainException($"Cada valor de tracking admite como máximo {TrackingValueMaxLength} caracteres.");
            if (!clean.TryAdd(key, value))
                throw new DomainException($"La clave de tracking '{key}' está repetida.");
        }
        return JsonSerializer.Serialize(clean);
    }

    // Deliberadamente simple: una regex "completa" del RFC 5322 rechaza emails reales y
    // acepta basura. La única validación definitiva es enviar un correo.
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailFormat();
}
