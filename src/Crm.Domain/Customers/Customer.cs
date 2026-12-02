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
    private readonly List<CustomerNote> _notes = [];

    private Customer() { }

    public long AccountId { get; private set; }
    public string Email { get; private set; } = null!;
    public string? FirstName { get; private set; }
    public string? LastName { get; private set; }
    public string? Phone { get; private set; }
    public CustomerStatus Status { get; private set; }
    public string TrackingJson { get; private set; } = "{}";
    public bool MarketingConsent { get; private set; }
    public DateTimeOffset? MarketingConsentAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<Address> Addresses => _addresses;
    public IReadOnlyCollection<CustomerTag> Tags => _tags;
    public IReadOnlyCollection<CustomerNote> Notes => _notes;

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

    public CustomerNote AddNote(string body, string? author)
    {
        var note = CustomerNote.Create(body, author);
        _notes.Add(note);
        Touch();
        Raise(new DomainEvent("customer.note_added",
            () => new { noteId = note.Id, note.Body, note.Author },
            () => Id));
        return note;
    }

    // Devuelve false si ya la tenía: poner dos veces la misma etiqueta no es un hecho nuevo,
    // así que no cambia nada ni registra evento.
    public bool AddTag(Tag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        if (tag.AccountId != AccountId)
            throw new DomainException("La etiqueta pertenece a otra cuenta.");
        if (_tags.Any(ct => ct.Tag.Name == tag.Name))
            return false;

        _tags.Add(CustomerTag.Create(tag));
        Touch();
        Raise(new DomainEvent("customer.tag_added", () => new { tag = tag.Name }, () => Id));
        return true;
    }

    public bool RemoveTag(string tagName)
    {
        var name = Tag.NormalizeName(tagName);
        var existing = _tags.FirstOrDefault(ct => ct.Tag.Name == name);
        if (existing is null)
            return false;

        _tags.Remove(existing);
        Touch();
        Raise(new DomainEvent("customer.tag_removed", () => new { tag = name }, () => Id));
        return true;
    }

    // El consentimiento tiene valor legal: guardo cuándo cambió y dejo un evento con el valor anterior.
    // Repetir el mismo valor no es un cambio de opinión del cliente, así que no se registra.
    public void SetMarketingConsent(bool consent)
    {
        if (MarketingConsent == consent)
            return;

        var previous = MarketingConsent;
        MarketingConsent = consent;
        MarketingConsentAt = DateTimeOffset.UtcNow;
        Touch();
        Raise(new DomainEvent("customer.consent_changed",
            () => new { from = previous, to = consent, at = MarketingConsentAt },
            () => Id));
    }

    public void Block() => ChangeStatus(CustomerStatus.Blocked, "customer.blocked");

    public void Unblock() => ChangeStatus(CustomerStatus.Active, "customer.unblocked");

    private void ChangeStatus(CustomerStatus newStatus, string eventType)
    {
        if (Status == newStatus)
            return;

        Status = newStatus;
        Touch();
        Raise(new DomainEvent(eventType, () => new { status = newStatus.ToString().ToLowerInvariant() }, () => Id));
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
