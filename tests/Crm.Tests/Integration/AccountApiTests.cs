using System.Net;
using System.Net.Http.Json;
using Crm.Application;
using Npgsql;

namespace Crm.Tests;

[Collection(IntegrationCollection.Name)]
public class AccountApiTests(CrmApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task CreateAccount_WithoutAdminKey_Returns401()
    {
        var response = await _client.PostAsJsonAsync("/admin/accounts", new CreateAccountRequest("Aurora"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CreateAccount_WithWrongAdminKey_Returns401()
    {
        var response = await _client.SendCreateAccountAsync(new CreateAccountRequest("Aurora"), adminKey: "incorrecta");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CreateAccount_WithEmptyName_Returns400WithTitleAndStatus()
    {
        var response = await _client.SendCreateAccountAsync(new CreateAccountRequest("  "));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemBody>();
        Assert.Equal(400, problem!.Status);
        Assert.False(string.IsNullOrWhiteSpace(problem.Title));
    }

    [Fact]
    public async Task CreateAccount_ReturnsApiKeyThatOpensApi()
    {
        var created = await _client.CreateAccountAsync("Tienda Aurora", "cop");

        Assert.StartsWith("crm_", created.ApiKey);
        Assert.Equal("COP", created.Currency);

        var me = await GetMeAsync(created.ApiKey);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var body = await me.Content.ReadFromJsonAsync<CurrentAccountResponse>();
        Assert.Equal(created.AccountId, body!.AccountId);
        Assert.Equal("Tienda Aurora", body.Name);
    }

    [Fact]
    public async Task CreateAccount_CreatesAdminOwnerWithInvitationAndNamedInitialKey()
    {
        var email = TestApi.UniqueEmail("Dueno");
        var response = await _client.SendCreateAccountAsync(new CreateAccountRequest("Con dueño", null, "  " + email.ToUpperInvariant()));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<CreateAccountResponse>())!;
        var invitation = created.OwnerInvitation;
        Assert.Equal(email.ToLowerInvariant(), invitation.Email);
        Assert.StartsWith("inv_", invitation.Token);
        Assert.True(invitation.ExpiresAt > DateTimeOffset.UtcNow.AddHours(71));

        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT u.account_id, u.role, u.password_hash IS NULL, u.invitation_token_hash, k.name " +
            "FROM users u JOIN api_keys k ON k.account_id = u.account_id WHERE u.id = @id", connection);
        command.Parameters.AddWithValue("id", invitation.UserId);
        await using var reader = await command.ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync());
        Assert.Equal(created.AccountId, reader.GetInt64(0));
        Assert.Equal("admin", reader.GetString(1));
        Assert.True(reader.GetBoolean(2));
        Assert.Matches("^[0-9a-f]{64}$", reader.GetString(3));
        Assert.NotEqual(invitation.Token, reader.GetString(3));
        Assert.Equal("Clave inicial", reader.GetString(4));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sin-arroba")]
    public async Task CreateAccount_WithoutValidOwnerEmail_Returns400(string? ownerEmail)
    {
        var response = await _client.SendCreateAccountAsync(new CreateAccountRequest("Sin dueño", null, ownerEmail));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateAccount_WithOwnerEmailAlreadyUsed_Returns409AndCreatesNothing()
    {
        var email = TestApi.UniqueEmail("repetido");
        var first = await _client.SendCreateAccountAsync(new CreateAccountRequest("Primera", null, email));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await _client.SendCreateAccountAsync(new CreateAccountRequest("Segunda repetida", null, email.ToUpperInvariant()));

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT count(*) FROM accounts WHERE name = 'Segunda repetida'", connection);
        Assert.Equal(0L, (long)(await command.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task Api_WithoutKey_Returns401()
    {
        var response = await _client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Api_WithUnknownKey_Returns401()
    {
        var response = await GetMeAsync("crm_no-existe-esta-key");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Api_WithRevokedKey_Returns401()
    {
        var created = await _client.CreateAccountAsync("Cuenta revocada");
        await ExecuteSqlAsync("UPDATE api_keys SET revoked = true WHERE account_id = @id", created.AccountId);

        var response = await GetMeAsync(created.ApiKey);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Database_StoresOnlyHashAndPrefixNeverPlainKey()
    {
        var created = await _client.CreateAccountAsync("Cuenta hash");

        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT key_hash, prefix FROM api_keys WHERE account_id = @id", connection);
        command.Parameters.AddWithValue("id", created.AccountId);
        await using var reader = await command.ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync());
        var hash = reader.GetString(0);
        var prefix = reader.GetString(1);
        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.NotEqual(created.ApiKey, hash);
        Assert.Equal(created.ApiKey[..12], prefix);
        Assert.False(await reader.ReadAsync());
    }

    [Fact]
    public async Task Health_DoesNotRequireKey()
    {
        var response = await _client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private Task<HttpResponseMessage> GetMeAsync(string apiKey)
    {
        var message = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        message.Headers.Add("X-Api-Key", apiKey);
        return _client.SendAsync(message);
    }

    private async Task ExecuteSqlAsync(string sql, long accountId)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", accountId);
        await command.ExecuteNonQueryAsync();
    }
}
