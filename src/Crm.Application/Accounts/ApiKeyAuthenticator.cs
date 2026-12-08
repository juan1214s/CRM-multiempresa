using System.Net;

namespace Crm.Application;

public sealed record ApiKeyIdentity(long Id, long AccountId, bool ReadOnly);

public sealed class ApiKeyAuthenticator(IApiKeyRepository apiKeys, IApiKeyHasher hasher, IUnitOfWork unitOfWork)
{
    // Una key inexistente y una revocada dan el mismo null: distinguirlas daría pistas a quien prueba keys.
    // clientIp queda en api_keys.last_used_ip: si una key aparece usada desde una IP extraña, se filtró.
    public async Task<ApiKeyIdentity?> AuthenticateAsync(string? plainKey, IPAddress? clientIp, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(plainKey))
            return null;

        var apiKey = await apiKeys.FindActiveByHashAsync(hasher.Hash(plainKey.Trim()), cancellationToken);
        if (apiKey is null)
            return null;

        apiKey.MarkUsed(DateTimeOffset.UtcNow, clientIp);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new ApiKeyIdentity(apiKey.Id, apiKey.AccountId, apiKey.ReadOnly);
    }
}
