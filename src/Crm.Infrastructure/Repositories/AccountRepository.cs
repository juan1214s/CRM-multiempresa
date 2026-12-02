using Crm.Application;
using Crm.Domain;

namespace Crm.Infrastructure;

internal sealed class AccountRepository(CrmDbContext db) : IAccountRepository
{
    public void Add(Account account) => db.Accounts.Add(account);

    public async Task<Account?> GetByIdAsync(long id, CancellationToken cancellationToken = default) =>
        await db.Accounts.FindAsync([id], cancellationToken);
}
