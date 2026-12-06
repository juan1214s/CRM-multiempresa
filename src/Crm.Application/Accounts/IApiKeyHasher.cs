namespace Crm.Application;

// Genera y resume secretos aleatorios de 256 bits: API keys ("crm_") y tokens de invitación ("inv_").
// El prefijo solo sirve para reconocer de un vistazo qué es cada secreto si aparece donde no debe.
public interface IApiKeyHasher
{
    public const string ApiKeyPrefix = "crm_";

    GeneratedApiKey Generate(string keyPrefix = ApiKeyPrefix);
    string Hash(string plainKey);
}

public sealed record GeneratedApiKey(string PlainKey, string Hash, string Prefix);
