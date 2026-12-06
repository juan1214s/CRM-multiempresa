using System.Net;
using System.Net.Http.Json;
using Crm.Application;

namespace Crm.Tests;

[Collection(IntegrationCollection.Name)]
public class ApiKeyManagementTests(CrmApiFactory factory)
{
    [Fact]
    public async Task Create_ReturnsTheKeyOnceAndItOpensTheApiOfTheSameAccount()
    {
        var (session, account) = await factory.NewAdminSessionAsync("Keys: crear");

        var response = await session.PostAsJsonAsync("/api/api-keys", new CreateApiKeyRequest("  Tienda en línea  "));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<CreatedApiKeyResponse>())!;
        Assert.Equal("Tienda en línea", created.Name);
        Assert.False(created.ReadOnly);
        Assert.StartsWith("crm_", created.ApiKey);
        Assert.Equal(created.ApiKey[..12], created.Prefix);

        var me = await factory.ForAccount(created.ApiKey).GetFromJsonAsync<CurrentAccountResponse>("/api/me");
        Assert.Equal(account.AccountId, me!.AccountId);
    }

    [Fact]
    public async Task List_ShowsNamesAndCreatorsButNeverTheSecret()
    {
        var (session, account) = await factory.NewAdminSessionAsync("Keys: listar");
        await session.PostAsJsonAsync("/api/api-keys", new CreateApiKeyRequest("Reportes", ReadOnly: true));

        var response = await session.GetAsync("/api/api-keys");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("keyHash", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(account.ApiKey, json);
        var keys = (await response.Content.ReadFromJsonAsync<List<ApiKeyResponse>>())!;
        Assert.Equal(2, keys.Count);
        Assert.Equal("Reportes", keys[0].Name);
        Assert.True(keys[0].ReadOnly);
        Assert.Equal(account.OwnerInvitation.UserId, keys[0].CreatedByUserId);
        Assert.Equal(AccountService.InitialApiKeyName, keys[1].Name);
        Assert.Null(keys[1].CreatedByUserId);
        Assert.Equal(account.ApiKey[..12], keys[1].Prefix);
    }

    [Fact]
    public async Task ReadOnlyKey_CanReadButGets403WhenWriting()
    {
        var (session, _) = await factory.NewAdminSessionAsync("Keys: solo lectura");
        var created = (await (await session.PostAsJsonAsync("/api/api-keys", new CreateApiKeyRequest("Reportes", ReadOnly: true)))
            .Content.ReadFromJsonAsync<CreatedApiKeyResponse>())!;
        var api = factory.ForAccount(created.ApiKey);

        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync("/api/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await api.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(TestApi.UniqueEmail()))).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Create_WithoutName_Returns400(string? name)
    {
        var (session, _) = await factory.NewAdminSessionAsync("Keys: sin nombre");

        var response = await session.PostAsJsonAsync("/api/api-keys", new CreateApiKeyRequest(name));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Revoke_StopsTheKeyAtOnceAndIsIdempotent()
    {
        var (session, account) = await factory.NewAdminSessionAsync("Keys: revocar");
        var keys = (await session.GetFromJsonAsync<List<ApiKeyResponse>>("/api/api-keys"))!;
        var initial = Assert.Single(keys);

        Assert.Equal(HttpStatusCode.NoContent, (await session.DeleteAsync($"/api/api-keys/{initial.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await session.DeleteAsync($"/api/api-keys/{initial.Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.ForAccount(account.ApiKey).GetAsync("/api/me")).StatusCode);
        var after = (await session.GetFromJsonAsync<List<ApiKeyResponse>>("/api/api-keys"))!;
        Assert.True(Assert.Single(after).Revoked);
    }

    [Fact]
    public async Task Revoke_UnknownKeyOrKeyOfAnotherAccount_Returns404()
    {
        var (session, _) = await factory.NewAdminSessionAsync("Keys: revocar ajena");
        var (otherSession, otherAccount) = await factory.NewAdminSessionAsync("Keys: dueña de la ajena");
        var otherKey = Assert.Single((await otherSession.GetFromJsonAsync<List<ApiKeyResponse>>("/api/api-keys"))!);

        Assert.Equal(HttpStatusCode.NotFound, (await session.DeleteAsync("/api/api-keys/999999999")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await session.DeleteAsync($"/api/api-keys/{otherKey.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await factory.ForAccount(otherAccount.ApiKey).GetAsync("/api/me")).StatusCode);
        Assert.DoesNotContain(await session.GetFromJsonAsync<List<ApiKeyResponse>>("/api/api-keys") ?? [], k => k.Id == otherKey.Id);
    }

    [Fact]
    public async Task WithApiKey_AllRoutesReturn403()
    {
        var account = await factory.CreateClient().CreateAccountAsync("Keys: con API key");
        var api = factory.ForAccount(account.ApiKey);

        Assert.Equal(HttpStatusCode.Forbidden, (await api.GetAsync("/api/api-keys")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.PostAsJsonAsync("/api/api-keys", new CreateApiKeyRequest("Otra"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.DeleteAsync("/api/api-keys/1")).StatusCode);
    }

    [Fact]
    public async Task AsMember_Returns403()
    {
        var (session, account) = await factory.NewAdminSessionAsync("Keys: como miembro");
        await factory.ExecuteSqlAsync("UPDATE users SET role = 'member' WHERE id = @id", account.OwnerInvitation.UserId);

        var response = await session.PostAsJsonAsync("/api/api-keys", new CreateApiKeyRequest("Otra"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await session.GetAsync("/api/api-keys")).StatusCode);
    }

    [Fact]
    public async Task WithoutCredentials_Returns401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync("/api/api-keys")).StatusCode);
    }
}
