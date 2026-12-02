namespace Crm.Application;

public sealed class ApiKeyAuthenticator(IApiKeyRepository apiKeys, IApiKeyHasher hasher, IUnitOfWork unitOfWork)
{
    // Devuelve la cuenta dueña de la key, o null si la key no existe o está revocada.
    // No distingue entre ambos casos para no dar pistas a quien prueba keys.
    public async Task<long?> AuthenticateAsync(string? plainKey, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(plainKey))
            return null;

        var apiKey = await apiKeys.FindActiveByHashAsync(hasher.Hash(plainKey.Trim()), cancellationToken);
        if (apiKey is null)
            return null;

        apiKey.MarkUsed(DateTimeOffset.UtcNow);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return apiKey.AccountId;
    }
}
