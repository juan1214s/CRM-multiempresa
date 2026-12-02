using Crm.Application;

namespace Crm.Api;

// Vive una petición: el middleware lo llena y el DbContext de esa misma petición lo lee.
public sealed class CurrentAccount : ICurrentAccount
{
    public long AccountId { get; private set; }
    public bool IsAuthenticated => AccountId > 0;

    public void Set(long accountId) => AccountId = accountId;
}
