using Crm.Application;
using Crm.Domain;

namespace Crm.Api;

// Vive una petición: el middleware lo llena y el DbContext de esa misma petición lo lee.
// Con API key solo se conoce la cuenta (y qué key fue); con sesión, también el usuario y su rol.
public sealed class CurrentAccount : ICurrentAccount, ICurrentUser
{
    public long AccountId { get; private set; }
    public bool IsAuthenticated => AccountId > 0;
    public long? UserId { get; private set; }
    public UserRole? Role { get; private set; }

    // Solo para los logs: saber qué key hizo una petición permite revocar la correcta si se filtra.
    public long? ApiKeyId { get; private set; }

    // "apikey", "session" o null si la petición no se autenticó.
    public string? AuthKind => ApiKeyId is not null ? "apikey" : UserId is not null ? "session" : null;

    public void Set(ApiKeyIdentity apiKey)
    {
        AccountId = apiKey.AccountId;
        ApiKeyId = apiKey.Id;
    }

    public void Set(UserSession session)
    {
        AccountId = session.AccountId;
        UserId = session.UserId;
        Role = session.Role;
    }
}
