using Crm.Application;

namespace Crm.Tests;

// Cuenta fija para crear un CrmDbContext fuera de una petición HTTP.
// 0 es "nadie": el filtro de cuenta no deja ver ninguna fila (lo que necesita una migración).
internal sealed class FixedAccount(long accountId) : ICurrentAccount
{
    public long AccountId => accountId;
    public bool IsAuthenticated => accountId > 0;
}
