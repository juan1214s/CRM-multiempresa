using Crm.Domain;

namespace Crm.Application;

public interface IAccountRepository
{
    void Add(Account account);
    Task<Account?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
}
