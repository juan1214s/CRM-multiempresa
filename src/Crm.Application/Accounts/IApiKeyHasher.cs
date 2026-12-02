namespace Crm.Application;

public interface IApiKeyHasher
{
    GeneratedApiKey Generate();
    string Hash(string plainKey);
}

public sealed record GeneratedApiKey(string PlainKey, string Hash, string Prefix);
