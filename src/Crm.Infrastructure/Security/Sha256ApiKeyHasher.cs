using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Crm.Application;
using Crm.Domain;

namespace Crm.Infrastructure;

// SHA-256 sin sal basta aquí, a diferencia de una contraseña: la key tiene 256 bits aleatorios,
// así que no hay diccionario que probar, y un hash rápido permite autenticar en cada petición.
// Lo mismo vale para los tokens de invitación, que también son 256 bits aleatorios.
public sealed class Sha256ApiKeyHasher : IApiKeyHasher
{
    private const int RandomBytes = 32;

    public GeneratedApiKey Generate(string keyPrefix = IApiKeyHasher.ApiKeyPrefix)
    {
        var plainKey = keyPrefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(RandomBytes));
        return new GeneratedApiKey(plainKey, Hash(plainKey), plainKey[..ApiKey.PrefixLength]);
    }

    public string Hash(string plainKey) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(plainKey)));
}
