using System.Net;
using System.Net.Http.Json;
using Crm.Application;
using Crm.Domain;

namespace Crm.Tests;

[Collection(IntegrationCollection.Name)]
public class AuthApiTests(CrmApiFactory factory)
{
    private const string NewPassword = "otra clave de prueba distinta";

    [Fact]
    public async Task AcceptInvitation_SetsPasswordOpensSessionAndSetsSafeCookie()
    {
        var account = await factory.CreateClient().CreateAccountAsync("Invitación aceptada");
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/auth/accept-invitation",
            new AcceptInvitationRequest(account.OwnerInvitation.Token, TestApi.Password));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<CurrentAccountResponse>())!;
        Assert.Equal(account.AccountId, body.AccountId);
        Assert.Equal(account.OwnerInvitation.Email, body.User!.Email);
        Assert.Equal("admin", body.User.Role);

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("crm_session=", StringComparison.Ordinal));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);

        var me = await client.GetFromJsonAsync<CurrentAccountResponse>("/api/me");
        Assert.Equal(account.AccountId, me!.AccountId);
        Assert.Equal(account.OwnerInvitation.UserId, me.User!.Id);
    }

    [Fact]
    public async Task AcceptInvitation_TokenIsSingleUse()
    {
        var account = await factory.CreateClient().CreateAccountAsync("Invitación usada");
        await factory.AcceptInvitationAsync(account.OwnerInvitation.Token);

        var again = await factory.CreateClient().PostAsJsonAsync("/auth/accept-invitation",
            new AcceptInvitationRequest(account.OwnerInvitation.Token, NewPassword));

        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }

    [Fact]
    public async Task AcceptInvitation_WithShortPassword_Returns400AndKeepsTokenUsable()
    {
        var account = await factory.CreateClient().CreateAccountAsync("Clave corta");

        var response = await factory.CreateClient().PostAsJsonAsync("/auth/accept-invitation",
            new AcceptInvitationRequest(account.OwnerInvitation.Token, "corta"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await factory.AcceptInvitationAsync(account.OwnerInvitation.Token);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("inv_no-existe")]
    public async Task AcceptInvitation_WithUnknownToken_Returns400(string? token)
    {
        var response = await factory.CreateClient().PostAsJsonAsync("/auth/accept-invitation",
            new AcceptInvitationRequest(token, TestApi.Password));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AcceptInvitation_WhenExpired_Returns400()
    {
        var account = await factory.CreateClient().CreateAccountAsync("Invitación vencida");
        await factory.ExecuteSqlAsync("UPDATE users SET invitation_expires_at = now() - interval '1 minute' WHERE id = @id",
            account.OwnerInvitation.UserId);

        var response = await factory.CreateClient().PostAsJsonAsync("/auth/accept-invitation",
            new AcceptInvitationRequest(account.OwnerInvitation.Token, TestApi.Password));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Login_WithCorrectCredentials_OpensSessionIgnoringEmailCase()
    {
        var (_, account) = await factory.NewAdminSessionAsync("Login correcto");

        var client = await factory.LoginAsync("  " + account.OwnerInvitation.Email.ToUpperInvariant());

        var me = await client.GetFromJsonAsync<CurrentAccountResponse>("/api/me");
        Assert.Equal(account.AccountId, me!.AccountId);
        Assert.Equal("Login correcto", me.Name);
        Assert.Equal(account.OwnerInvitation.Email, me.User!.Email);
    }

    [Fact]
    public async Task Login_WrongPasswordAndUnknownEmail_GiveTheSame401()
    {
        var (_, account) = await factory.NewAdminSessionAsync("Login fallido");
        var client = factory.CreateClient();

        var wrongPassword = await client.PostAsJsonAsync("/auth/login", new LoginRequest(account.OwnerInvitation.Email, "no es la clave correcta"));
        var unknownEmail = await client.PostAsJsonAsync("/auth/login", new LoginRequest(TestApi.UniqueEmail("nadie"), TestApi.Password));

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
        var first = await wrongPassword.Content.ReadFromJsonAsync<ProblemBody>();
        var second = await unknownEmail.Content.ReadFromJsonAsync<ProblemBody>();
        Assert.Equal(first, second);
        Assert.False(wrongPassword.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Login_WithPendingInvitation_Returns401()
    {
        var account = await factory.CreateClient().CreateAccountAsync("Login pendiente");

        var response = await factory.CreateClient().PostAsJsonAsync("/auth/login", new LoginRequest(account.OwnerInvitation.Email, TestApi.Password));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_LocksAfterRepeatedFailuresEvenWithTheRightPassword_UntilTheLockExpires()
    {
        var (_, account) = await factory.NewAdminSessionAsync("Login bloqueado");
        var email = account.OwnerInvitation.Email;
        var client = factory.CreateClient();

        for (var i = 0; i < User.MaxFailedLogins; i++)
            await client.PostAsJsonAsync("/auth/login", new LoginRequest(email, "no es la clave correcta"));

        var whileLocked = await client.PostAsJsonAsync("/auth/login", new LoginRequest(email, TestApi.Password));
        Assert.Equal(HttpStatusCode.Unauthorized, whileLocked.StatusCode);

        await factory.ExecuteSqlAsync("UPDATE users SET locked_until = now() - interval '1 second' WHERE id = @id", account.OwnerInvitation.UserId);
        await factory.LoginAsync(email);
    }

    [Fact]
    public async Task Logout_ClosesTheSession()
    {
        var (session, _) = await factory.NewAdminSessionAsync("Logout");

        var response = await session.PostAsync("/auth/logout", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await session.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task Session_StopsWorkingOnTheNextRequestWhenTheUserIsDeactivated()
    {
        var (session, account) = await factory.NewAdminSessionAsync("Sesión desactivada");
        Assert.Equal(HttpStatusCode.OK, (await session.GetAsync("/api/me")).StatusCode);

        await factory.ExecuteSqlAsync("UPDATE users SET active = false WHERE id = @id", account.OwnerInvitation.UserId);

        var response = await session.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("crm_session=;", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Session_StopsWorkingWhenItsVersionIsOutdated()
    {
        var (session, account) = await factory.NewAdminSessionAsync("Sesión vieja");

        await factory.ExecuteSqlAsync("UPDATE users SET session_version = session_version + 1 WHERE id = @id", account.OwnerInvitation.UserId);

        Assert.Equal(HttpStatusCode.Unauthorized, (await session.GetAsync("/api/me")).StatusCode);
    }

    [Fact]
    public async Task Session_CanUseTheCrmAndSeesTheSameDataAsTheAccountApiKey()
    {
        var (session, account) = await factory.NewAdminSessionAsync("Sesión con datos");

        var created = await session.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(TestApi.UniqueEmail()));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var customer = (await created.Content.ReadFromJsonAsync<CustomerDetailResponse>())!;

        var viaKey = await factory.ForAccount(account.ApiKey).GetAsync($"/api/customers/{customer.Id}");
        Assert.Equal(HttpStatusCode.OK, viaKey.StatusCode);
        var me = await factory.ForAccount(account.ApiKey).GetFromJsonAsync<CurrentAccountResponse>("/api/me");
        Assert.Null(me!.User);
    }

    [Fact]
    public async Task ChangePassword_ClosesOtherSessionsKeepsThisOneAndSwapsTheCredential()
    {
        var (session, account) = await factory.NewAdminSessionAsync("Cambio de clave");
        var email = account.OwnerInvitation.Email;
        var otherDevice = await factory.LoginAsync(email);

        var response = await session.PostAsJsonAsync("/api/me/password", new ChangePasswordRequest(TestApi.Password, NewPassword));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await session.GetAsync("/api/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await otherDevice.GetAsync("/api/me")).StatusCode);
        var withOld = await factory.CreateClient().PostAsJsonAsync("/auth/login", new LoginRequest(email, TestApi.Password));
        Assert.Equal(HttpStatusCode.Unauthorized, withOld.StatusCode);
        await factory.LoginAsync(email, NewPassword);
    }

    [Fact]
    public async Task ChangePassword_WithWrongCurrentPassword_Returns400()
    {
        var (session, _) = await factory.NewAdminSessionAsync("Cambio de clave fallido");

        var response = await session.PostAsJsonAsync("/api/me/password", new ChangePasswordRequest("no es la clave correcta", NewPassword));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ChangePassword_WithApiKey_Returns403()
    {
        var account = await factory.CreateClient().CreateAccountAsync("Cambio de clave con key");

        var response = await factory.ForAccount(account.ApiKey).PostAsJsonAsync("/api/me/password",
            new ChangePasswordRequest(TestApi.Password, NewPassword));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ReadOnlyApiKey_CanReadButNotWrite()
    {
        var account = await factory.CreateClient().CreateAccountAsync("Key de solo lectura");
        await factory.ExecuteSqlAsync("UPDATE api_keys SET read_only = true WHERE account_id = @id", account.AccountId);
        var api = factory.ForAccount(account.ApiKey);

        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync("/api/customers")).StatusCode);
        var write = await api.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(TestApi.UniqueEmail()));
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
    }

    [Fact]
    public async Task ApiKeyWinsOverSessionWhenBothAreSent()
    {
        var (session, _) = await factory.NewAdminSessionAsync("Sesión con key ajena");
        var other = await factory.CreateClient().CreateAccountAsync("Dueña de la key");

        var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Add("X-Api-Key", other.ApiKey);
        var me = await (await session.SendAsync(request)).Content.ReadFromJsonAsync<CurrentAccountResponse>();

        Assert.Equal(other.AccountId, me!.AccountId);
        Assert.Null(me.User);
    }

    [Fact]
    public async Task SessionKeys_AreStoredInTheDatabase()
    {
        await factory.NewAdminSessionAsync("Claves de sesión");

        Assert.True(await factory.ScalarAsync<long>("SELECT count(*) FROM data_protection_keys", 0) > 0);
    }
}
