using Crm.Domain;

namespace Crm.Application;

public sealed class AccountService(
    IAccountRepository accounts,
    IApiKeyRepository apiKeys,
    IApiKeyHasher hasher,
    IUnitOfWork unitOfWork,
    ICurrentAccount currentAccount)
{
    public async Task<CreateAccountResponse> CreateAsync(CreateAccountRequest request, CancellationToken cancellationToken = default)
    {
        var account = Account.Create(request.Name, request.Currency);
        var generated = hasher.Generate();
        var apiKey = ApiKey.Create(account, generated.Hash, generated.Prefix);

        accounts.Add(account);
        apiKeys.Add(apiKey);
        // Un solo guardado: la cuenta y su key nacen juntas o no nace ninguna.
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new CreateAccountResponse(account.Id, account.Name, account.Currency, generated.PlainKey);
    }

    public async Task<CurrentAccountResponse> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        var account = await accounts.GetByIdAsync(currentAccount.AccountId, cancellationToken)
            ?? throw new NotFoundException("La cuenta no existe.");
        return new CurrentAccountResponse(account.Id, account.Name, account.Currency);
    }
}
