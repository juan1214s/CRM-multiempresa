using Crm.Domain;

namespace Crm.Application;

// La usan el alta de empresas (clave inicial) y la gestión de keys: un solo lugar
// donde se genera el secreto y se crea la entidad con su hash.
internal static class ApiKeyIssuer
{
    public static (ApiKey ApiKey, string PlainKey) Issue(
        IApiKeyHasher hasher, Account account, string? name, bool readOnly = false, long? createdByUserId = null)
    {
        var generated = hasher.Generate();
        var apiKey = ApiKey.Create(account, name!, generated.Hash, generated.Prefix, readOnly, createdByUserId);
        return (apiKey, generated.PlainKey);
    }
}
