using Crm.Application;
using Crm.Domain;

namespace Crm.Api;

// Vive una petición: el middleware lo llena y el DbContext de esa misma petición lo lee.
// Con API key solo se conoce la cuenta; con sesión, también el usuario y su rol.
public sealed class CurrentAccount : ICurrentAccount, ICurrentUser
{
    public long AccountId { get; private set; }
    public bool IsAuthenticated => AccountId > 0;
    public long? UserId { get; private set; }
    public UserRole? Role { get; private set; }

    public void Set(long accountId) => AccountId = accountId;

    public void Set(UserSession session)
    {
        AccountId = session.AccountId;
        UserId = session.UserId;
        Role = session.Role;
    }
}
