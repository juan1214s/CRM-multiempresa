using Crm.Domain;
using Microsoft.Extensions.Logging;

namespace Crm.Application;

// Gestión de las keys de la empresa desde el dashboard. Los endpoints exigen sesión de admin;
// el servicio confía en eso y solo usa la cuenta y el usuario actuales.
public sealed class ApiKeyService(
    IAccountRepository accounts,
    IApiKeyRepository apiKeys,
    IApiKeyHasher hasher,
    IUnitOfWork unitOfWork,
    ICurrentAccount currentAccount,
    ICurrentUser currentUser,
    ILogger<ApiKeyService> logger)
{
    public async Task<CreatedApiKeyResponse> CreateAsync(CreateApiKeyRequest request, CancellationToken cancellationToken = default)
    {
        var account = await accounts.GetByIdAsync(currentAccount.AccountId, cancellationToken)
            ?? throw new NotFoundException("La cuenta no existe.");

        var (apiKey, plainKey) = ApiKeyIssuer.Issue(hasher, account, request.Name, request.ReadOnly, currentUser.UserId);
        apiKeys.Add(apiKey);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        AppLog.ApiKeyCreated(logger, apiKey.Id, apiKey.Name, apiKey.Prefix, apiKey.ReadOnly, currentUser.UserId, currentAccount.AccountId);

        return new CreatedApiKeyResponse(apiKey.Id, apiKey.Name, apiKey.Prefix, apiKey.ReadOnly, plainKey, apiKey.CreatedAt);
    }

    public async Task<IReadOnlyList<ApiKeyResponse>> ListAsync(CancellationToken cancellationToken = default) =>
        (await apiKeys.ListAsync(cancellationToken)).Select(ToResponse).ToList();

    // Idempotente: revocar una key ya revocada no es un error, el resultado es el mismo.
    public async Task RevokeAsync(long id, CancellationToken cancellationToken = default)
    {
        var apiKey = await apiKeys.GetByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException("La API key no existe.");
        if (apiKey.Revoked)
            return;

        apiKey.Revoke();
        await unitOfWork.SaveChangesAsync(cancellationToken);
        AppLog.ApiKeyRevoked(logger, apiKey.Id, apiKey.Name, apiKey.Prefix, currentUser.UserId, currentAccount.AccountId);
    }

    private static ApiKeyResponse ToResponse(ApiKey k) =>
        new(k.Id, k.Name, k.Prefix, k.ReadOnly, k.Revoked, k.LastUsedAt, k.LastUsedIp?.ToString(), k.CreatedByUserId, k.CreatedAt);
}
