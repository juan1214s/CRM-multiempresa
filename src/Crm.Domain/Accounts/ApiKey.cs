namespace Crm.Domain;

// La key en claro nunca llega aquí: si la base se filtra, los hashes no sirven para entrar.
public sealed class ApiKey : Entity, IAccountScoped
{
    public const int PrefixLength = 12;
    private const int Sha256HexLength = 64;

    private ApiKey() { }

    public long AccountId { get; private set; }
    public string KeyHash { get; private set; } = null!;
    public string Prefix { get; private set; } = null!;
    public bool Revoked { get; private set; }
    public DateTimeOffset? LastUsedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    // Se recibe la cuenta y no su Id porque en el alta la cuenta aún no tiene Id:
    // EF Core enlaza la FK al guardar ambas filas en el mismo SaveChanges.
    public Account Account { get; private set; } = null!;

    public static ApiKey Create(Account account, string keyHash, string prefix)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (keyHash is not { Length: Sha256HexLength })
            throw new DomainException("El hash de la API key debe ser SHA-256 en hexadecimal.");
        if (prefix is not { Length: PrefixLength })
            throw new DomainException($"El prefijo de la API key debe tener {PrefixLength} caracteres.");

        return new ApiKey
        {
            Account = account,
            AccountId = account.Id,
            KeyHash = keyHash,
            Prefix = prefix,
            CreatedAt = DateTimeOffset.UtcNow
        };
    }

    public void Revoke() => Revoked = true;

    public void MarkUsed(DateTimeOffset when) => LastUsedAt = when.ToUniversalTime();
}
