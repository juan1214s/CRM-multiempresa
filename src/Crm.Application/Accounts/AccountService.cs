using Crm.Domain;
using Microsoft.Extensions.Logging;

namespace Crm.Application;

public sealed class AccountService(
    IAccountRepository accounts,
    IApiKeyRepository apiKeys,
    IUserRepository users,
    IApiKeyHasher hasher,
    IUnitOfWork unitOfWork,
    ICurrentAccount currentAccount,
    ICurrentUser currentUser,
    TimeProvider clock,
    ILogger<AccountService> logger)
{
    public const string InitialApiKeyName = "Clave inicial";

    public async Task<CreateAccountResponse> CreateAsync(CreateAccountRequest request, CancellationToken cancellationToken = default)
    {
        var account = Account.Create(request.Name, request.Currency);
        var (apiKey, plainKey) = ApiKeyIssuer.Issue(hasher, account, InitialApiKeyName);

        // Toda empresa nace con un administrador: sin él, nadie podría crear keys ni invitar usuarios.
        var (owner, invitation) = Invitations.Create(hasher, account, request.OwnerEmail!, UserRole.Admin, clock.GetUtcNow());
        await Invitations.EnsureEmailIsFreeAsync(users, owner.Email, cancellationToken);

        accounts.Add(account);
        apiKeys.Add(apiKey);
        users.Add(owner);
        // Un solo guardado: la cuenta, su key y su admin nacen juntos o no nace ninguno.
        await unitOfWork.SaveChangesAsync(cancellationToken);
        AppLog.AccountCreated(logger, account.Id, account.Name, owner.Email);

        return new CreateAccountResponse(account.Id, account.Name, account.Currency, plainKey,
            Invitations.ToResponse(owner, invitation));
    }

    public async Task<CurrentAccountResponse> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        var account = await accounts.GetByIdAsync(currentAccount.AccountId, cancellationToken)
            ?? throw new NotFoundException("La cuenta no existe.");
        var user = currentUser.UserId is { } userId ? await users.GetByIdAsync(userId, cancellationToken) : null;
        return new CurrentAccountResponse(account.Id, account.Name, account.Currency,
            user is null ? null : AuthService.ToResponse(user));
    }
}
