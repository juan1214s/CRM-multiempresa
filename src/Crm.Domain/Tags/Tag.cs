namespace Crm.Domain;

public sealed class Tag : Entity, IAccountScoped
{
    public const int NameMaxLength = 60;

    private Tag() { }

    public long AccountId { get; private set; }
    public string Name { get; private set; } = null!;
    public DateTimeOffset CreatedAt { get; private set; }

    public static Tag Create(long accountId, string name)
    {
        if (accountId <= 0)
            throw new DomainException("La etiqueta debe pertenecer a una cuenta.");

        return new Tag { AccountId = accountId, Name = NormalizeName(name), CreatedAt = DateTimeOffset.UtcNow };
    }

    // En minúsculas para que "VIP" y "vip" sean la misma etiqueta y no dos casi iguales.
    public static string NormalizeName(string? name)
    {
        var normalized = name?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalized) || normalized.Length > NameMaxLength)
            throw new DomainException($"El nombre de la etiqueta debe tener de 1 a {NameMaxLength} caracteres.");
        return normalized;
    }
}
