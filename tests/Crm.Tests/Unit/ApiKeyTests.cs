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
        Assert.Throws<DomainException>(() => ApiKey.Create(account, "Tienda", "corto", "crm_12345678"));
    }

    [Fact]
    public void Create_RejectsPrefixOfWrongLength()
    {
        var account = Account.Create("Aurora");
        Assert.Throws<DomainException>(() => ApiKey.Create(account, "Tienda", new string('a', 64), "crm_"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_RequiresName(string name)
    {
        var generated = _hasher.Generate();
        Assert.Throws<DomainException>(() => ApiKey.Create(Account.Create("Aurora"), name, generated.Hash, generated.Prefix));
    }

    [Fact]
    public void Create_RejectsNameLongerThanLimit()
    {
        var generated = _hasher.Generate();
        var name = new string('n', ApiKey.NameMaxLength + 1);
        Assert.Throws<DomainException>(() => ApiKey.Create(Account.Create("Aurora"), name, generated.Hash, generated.Prefix));
    }

    [Fact]
    public void Create_TrimsNameAndKeepsReadOnlyAndCreator()
    {
        var generated = _hasher.Generate();

        var apiKey = ApiKey.Create(Account.Create("Aurora"), "  Reportes  ", generated.Hash, generated.Prefix, readOnly: true, createdByUserId: 7);

        Assert.Equal("Reportes", apiKey.Name);
        Assert.True(apiKey.ReadOnly);
        Assert.Equal(7, apiKey.CreatedByUserId);
    }

    [Fact]
    public void Revoke_MarksKeyAsRevoked()
    {
        var generated = _hasher.Generate();
        var apiKey = ApiKey.Create(Account.Create("Aurora"), "Tienda", generated.Hash, generated.Prefix);

        apiKey.Revoke();

        Assert.True(apiKey.Revoked);
    }
}
