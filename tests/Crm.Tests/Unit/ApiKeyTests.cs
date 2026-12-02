using Crm.Domain;
using Crm.Infrastructure;

namespace Crm.Tests;

public class ApiKeyTests
{
    private readonly Sha256ApiKeyHasher _hasher = new();

    [Fact]
    public void Generate_ReturnsPrefixedKeyWithMatchingHashAndPrefix()
    {
        var generated = _hasher.Generate();

        Assert.StartsWith("crm_", generated.PlainKey);
        Assert.Equal(ApiKey.PrefixLength, generated.Prefix.Length);
        Assert.StartsWith(generated.Prefix, generated.PlainKey);
        Assert.Equal(_hasher.Hash(generated.PlainKey), generated.Hash);
        Assert.Matches("^[0-9a-f]{64}$", generated.Hash);
    }

    [Fact]
    public void Generate_ProducesDifferentKeysEachTime()
    {
        Assert.NotEqual(_hasher.Generate().PlainKey, _hasher.Generate().PlainKey);
    }

    [Fact]
    public void Hash_IsDeterministicAndDiffersForDifferentKeys()
    {
        Assert.Equal(_hasher.Hash("crm_abc"), _hasher.Hash("crm_abc"));
        Assert.NotEqual(_hasher.Hash("crm_abc"), _hasher.Hash("crm_abd"));
    }

    [Fact]
    public void Create_RejectsHashThatIsNotSha256Hex()
    {
        var account = Account.Create("Aurora");
        Assert.Throws<DomainException>(() => ApiKey.Create(account, "corto", "crm_12345678"));
    }

    [Fact]
    public void Create_RejectsPrefixOfWrongLength()
    {
        var account = Account.Create("Aurora");
        Assert.Throws<DomainException>(() => ApiKey.Create(account, new string('a', 64), "crm_"));
    }

    [Fact]
    public void Revoke_MarksKeyAsRevoked()
    {
        var generated = _hasher.Generate();
        var apiKey = ApiKey.Create(Account.Create("Aurora"), generated.Hash, generated.Prefix);

        apiKey.Revoke();

        Assert.True(apiKey.Revoked);
    }
}
