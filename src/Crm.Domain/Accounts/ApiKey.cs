using System.Net;

namespace Crm.Domain;

// La key en claro nunca llega aquí: si la base se filtra, los hashes no sirven para entrar.
public sealed class ApiKey : Entity, IAccountScoped
{
    public const int PrefixLength = 12;
    public const int NameMaxLength = 100;
    private const int Sha256HexLength = 64;

    private ApiKey() { }

    public long AccountId { get; private set; }

    // Para qué se usa la key ("Tienda en línea", "ERP"): sin esto, un listado de prefijos
    // no dice cuál revocar cuando una integración deja de usarse o se filtra.
    public string Name { get; private set; } = null!;

    // Una key de solo lectura sirve para reportes o tableros externos: si se filtra,
    // nadie puede modificar ni borrar datos con ella.
    public bool ReadOnly { get; private set; }

    // Null en la key que nace con la empresa: todavía no hay ningún usuario que la cree.
    public long? CreatedByUserId { get; private set; }
    public string KeyHash { get; private set; } = null!;
    public string Prefix { get; private set; } = null!;
    public bool Revoked { get; private set; }
    public DateTimeOffset? LastUsedAt { get; private set; }

    // Desde dónde se usó la última vez: si una key de la tienda aparece usada desde otra IP,
    // probablemente se filtró y hay que revocarla.
    public IPAddress? LastUsedIp { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    // Se recibe la cuenta y no su Id porque en el alta la cuenta aún no tiene Id:
    // EF Core enlaza la FK al guardar ambas filas en el mismo SaveChanges.
    public Account Account { get; private set; } = null!;

    public static ApiKey Create(
        Account account, string name, string keyHash, string prefix, bool readOnly = false, long? createdByUserId = null)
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
            Name = Text.Required(name, "name", NameMaxLength),
            ReadOnly = readOnly,
            CreatedByUserId = createdByUserId,
            KeyHash = keyHash,
            Prefix = prefix,
            CreatedAt = DateTimeOffset.UtcNow
        };
    }

    public void Revoke() => Revoked = true;

    public void MarkUsed(DateTimeOffset when, IPAddress? ip)
    {
        LastUsedAt = when.ToUniversalTime();
        LastUsedIp = ip;
    }
}
