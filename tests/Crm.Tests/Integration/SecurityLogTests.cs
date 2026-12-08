using System.Net;
using System.Net.Http.Json;
using Crm.Application;
using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;

namespace Crm.Tests;

// Eventos de seguridad y auditoría: qué queda registrado cuando alguien entra, falla, es bloqueado
// o cambia accesos, desde qué IP, y que nunca quede escrita una contraseña, key o token.
[Collection(IntegrationCollection.Name)]
public class SecurityLogTests(CrmApiFactory factory)
{
    private const string WrongPassword = "una clave equivocada pero larga";

    [Fact]
    public async Task LoginSucceeded_LogsEmailAndIpAndStoresTheIpOnTheUser()
    {
        await using var app = factory.WithObservability();
        var (_, account) = await NewAdminSessionAsync(app);

        var client = ClientFrom(app, "203.0.113.20");
        var response = await client.PostAsJsonAsync("/auth/login", new LoginRequest(account.OwnerInvitation.Email, TestApi.Password));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var log = Assert.Single(app.Events("LoginSucceeded"), r => r.State("ClientIp") == "203.0.113.20");
        Assert.Equal(account.OwnerInvitation.Email, log.State("Email"));
        Assert.Equal(account.AccountId.ToString(), log.State("AccountId"));

        var users = await client.GetFromJsonAsync<List<UserResponse>>("/api/users");
        Assert.Equal("203.0.113.20", Assert.Single(users!).LastLoginIp);
        Assert.DoesNotContain(TestApi.Password, app.AllText());
    }

    [Fact]
    public async Task LoginFailed_LogsTheRealReasonWithEmailAndIpButNeverThePassword()
    {
        await using var app = factory.WithObservability();
        var (_, account) = await NewAdminSessionAsync(app);
        var unknown = TestApi.UniqueEmail("nadie");
        var client = ClientFrom(app, "198.51.100.7");
        using var logins = new MetricCollector<long>(app.Services.GetRequiredService<IMeterFactory>(), CrmMetrics.MeterName, "crm.auth.logins");

        await client.PostAsJsonAsync("/auth/login", new LoginRequest(account.OwnerInvitation.Email, WrongPassword));
        await client.PostAsJsonAsync("/auth/login", new LoginRequest(unknown, WrongPassword));

        var failures = app.Events("LoginFailed");
        Assert.Contains(failures, r => r.State("Email") == account.OwnerInvitation.Email && r.State("Reason") == "wrong_password");
        Assert.Contains(failures, r => r.State("Email") == unknown && r.State("Reason") == "unknown_email");
        Assert.All(failures, r =>
        {
            Assert.Equal(LogLevel.Warning, r.Level);
            Assert.Equal("198.51.100.7", r.State("ClientIp"));
        });
        Assert.DoesNotContain(WrongPassword, app.AllText());
        Assert.Equal(2, logins.GetMeasurementSnapshot().Count(m => (string?)m.Tags["result"] == "failed"));
    }

    [Fact]
    public async Task LoginLocked_IsLoggedWithTheUnlockTime()
    {
        await using var app = factory.WithObservability();
        var email = TestApi.UniqueEmail("bloqueado");
        var client = ClientFrom(app, "198.51.100.8");

        for (var i = 0; i < Crm.Domain.LoginThrottle.MaxAttempts + 1; i++)
            await client.PostAsJsonAsync("/auth/login", new LoginRequest(email, WrongPassword));

        var locked = Assert.Single(app.Events("LoginLocked"));
        Assert.Equal(email, locked.State("Email"));
        Assert.Equal("198.51.100.8", locked.State("ClientIp"));
        Assert.False(string.IsNullOrEmpty(locked.State("LockedUntil")));
    }

    [Fact]
    public async Task ApiKeyUse_StoresTheIpAndShowsItInTheListing()
    {
        await using var app = factory.WithObservability();
        var (session, account) = await NewAdminSessionAsync(app);

        var integration = ClientFrom(app, "2001:db8::42");
        integration.DefaultRequestHeaders.Add("X-Api-Key", account.ApiKey);
        Assert.Equal(HttpStatusCode.OK, (await integration.GetAsync("/api/me")).StatusCode);

        var keys = await session.GetFromJsonAsync<List<ApiKeyResponse>>("/api/api-keys");
        Assert.Equal("2001:db8::42", Assert.Single(keys!).LastUsedIp);
    }

    [Fact]
    public async Task RejectedCredentials_LogTheReasonAndIp()
    {
        await using var app = factory.WithObservability();
        var client = ClientFrom(app, "198.51.100.9");
        using var rejections = new MetricCollector<long>(app.Services.GetRequiredService<IMeterFactory>(), CrmMetrics.MeterName, "crm.auth.rejections");

        await client.GetAsync("/api/me");
        var badKey = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        badKey.Headers.Add("X-Api-Key", "crm_KeyInventadaQueNoDebeQuedar");
        await client.SendAsync(badKey);

        var reasons = app.Events("AuthRejected").Select(r => (r.State("Reason"), r.State("ClientIp"))).ToList();
        Assert.Equal([("missing_credentials", "198.51.100.9"), ("invalid_api_key", "198.51.100.9")], reasons);
        Assert.DoesNotContain("KeyInventada", app.AllText());
        Assert.Equal(["missing_credentials", "invalid_api_key"],
            rejections.GetMeasurementSnapshot().Select(m => (string?)m.Tags["reason"]).ToList());
    }

    [Fact]
    public async Task ReadOnlyKeyWriting_IsLoggedWithTheKeyId()
    {
        await using var app = factory.WithObservability();
        var (session, account) = await NewAdminSessionAsync(app);
        var created = await (await session.PostAsJsonAsync("/api/api-keys", new CreateApiKeyRequest("Reportes", ReadOnly: true)))
            .Content.ReadFromJsonAsync<CreatedApiKeyResponse>();
        var reports = ClientFrom(app);
        reports.DefaultRequestHeaders.Add("X-Api-Key", created!.ApiKey);

        var response = await reports.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(TestApi.UniqueEmail()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var log = Assert.Single(app.Events("ReadOnlyKeyRejected"));
        Assert.Equal(created.Id.ToString(), log.State("ApiKeyId"));
        Assert.Equal(account.AccountId.ToString(), log.State("AccountId"));
        Assert.DoesNotContain(created.ApiKey, app.AllText());
    }

    [Fact]
    public async Task WrongAdminKey_IsLoggedWithoutTheKey()
    {
        await using var app = factory.WithObservability();
        var client = ClientFrom(app, "198.51.100.10");

        var response = await client.SendCreateAccountAsync(
            new CreateAccountRequest("Intruso", null, TestApi.UniqueEmail()), adminKey: "clave-admin-adivinada");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var log = Assert.Single(app.Events("AdminKeyRejected"));
        Assert.Equal("198.51.100.10", log.State("ClientIp"));
        Assert.DoesNotContain("clave-admin-adivinada", app.AllText());
    }

    [Fact]
    public async Task AccessChanges_AreAuditedWithTheActorAndNeverWithSecrets()
    {
        await using var app = factory.WithObservability();
        var (session, account) = await NewAdminSessionAsync(app);
        var adminId = (await session.GetFromJsonAsync<CurrentAccountResponse>("/api/me"))!.User!.Id.ToString();

        var key = await (await session.PostAsJsonAsync("/api/api-keys", new CreateApiKeyRequest("ERP")))
            .Content.ReadFromJsonAsync<CreatedApiKeyResponse>();
        await session.DeleteAsync($"/api/api-keys/{key!.Id}");
        var invitation = await (await session.PostAsJsonAsync("/api/users", new InviteUserRequest(TestApi.UniqueEmail("ana"))))
            .Content.ReadFromJsonAsync<InvitationResponse>();
        await session.PatchAsJsonAsync($"/api/users/{invitation!.UserId}", new UpdateUserRequest(Role: "admin"));

        var accountId = account.AccountId.ToString();
        Assert.Equal(accountId, Assert.Single(app.Events("AccountCreated")).State("AccountId"));
        foreach (var name in new[] { "ApiKeyCreated", "ApiKeyRevoked", "UserInvited", "UserUpdated" })
        {
            var log = Assert.Single(app.Events(name));
            Assert.Equal(adminId, log.State("ActorUserId"));
            Assert.Equal(accountId, log.State("AccountId"));
        }

        var updated = Assert.Single(app.Events("UserUpdated"));
        Assert.Equal(("member", "admin"), (updated.State("OldRole"), updated.State("Role")));
        Assert.Equal(invitation.Email, Assert.Single(app.Events("UserInvited")).State("Email"));

        var all = app.AllText();
        Assert.DoesNotContain(key.ApiKey, all);
        Assert.DoesNotContain(account.ApiKey, all);
        Assert.DoesNotContain(invitation.Token, all);
        Assert.DoesNotContain(account.OwnerInvitation.Token, all);
    }

    private static HttpClient ClientFrom(WebApplicationFactory<Program> app, string? ip = null)
    {
        var client = app.CreateClient();
        if (ip is not null)
            client.DefaultRequestHeaders.Add(ObservedApi.RemoteIpHeader, ip);
        return client;
    }

    // Como TestApi.NewAdminSessionAsync, pero contra la instancia que captura los logs.
    private static async Task<(HttpClient Session, CreateAccountResponse Account)> NewAdminSessionAsync(WebApplicationFactory<Program> app)
    {
        var account = await app.CreateClient().CreateAccountAsync("Empresa auditada");
        var session = app.CreateClient();
        var response = await session.PostAsJsonAsync("/auth/accept-invitation",
            new AcceptInvitationRequest(account.OwnerInvitation.Token, TestApi.Password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (session, account);
    }
}
