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

        var wrongPassword = await client.PostAsJsonAsync("/auth/login", new LoginRequest(account.OwnerInvitation.Email, WrongPassword));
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

    private const string WrongPassword = "no es la clave correcta";

    private static Task<HttpResponseMessage> PostLoginAsync(HttpClient client, string? email, string? password) =>
        client.PostAsJsonAsync("/auth/login", new LoginRequest(email, password));

    // Agota los intentos del email con contraseñas incorrectas: todos responden 401.
    private static async Task UseUpAttemptsAsync(HttpClient client, string email)
    {
        for (var i = 0; i < LoginThrottle.MaxAttempts; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await PostLoginAsync(client, email, WrongPassword)).StatusCode);
    }

    private static void AssertRetryAfter(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        var seconds = response.Headers.RetryAfter?.Delta?.TotalSeconds;
        Assert.NotNull(seconds);
        Assert.InRange(seconds.Value, 1, LoginThrottle.LockoutDuration.TotalSeconds);
    }

    [Theory]
    [InlineData(null, TestApi.Password)]
    [InlineData("", TestApi.Password)]
    [InlineData("   ", TestApi.Password)]
    [InlineData("sin-arroba", TestApi.Password)]
    [InlineData("ana@correo.com", null)]
    [InlineData("ana@correo.com", "")]
    public async Task Login_WithMissingOrMalformedInput_Returns400(string? email, string? password)
    {
        var response = await PostLoginAsync(factory.CreateClient(), email, password);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Login_WithPasswordLongerThanTheMaximum_Returns400()
    {
        var response = await PostLoginAsync(factory.CreateClient(), TestApi.UniqueEmail("larga"), new string('x', User.PasswordMaxLength + 1));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Login_InvalidRequestsDoNotUseUpAttempts()
    {
        var (_, account) = await factory.NewAdminSessionAsync("Login con peticiones inválidas");
        var email = account.OwnerInvitation.Email;
        var client = factory.CreateClient();

        for (var i = 0; i <= LoginThrottle.MaxAttempts; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await PostLoginAsync(client, email, "")).StatusCode);

        await factory.LoginAsync(email);
    }

    [Fact]
    public async Task Login_LocksAfterRepeatedFailuresEvenWithTheRightPassword_UntilTheLockExpires()
    {
        var (_, account) = await factory.NewAdminSessionAsync("Login bloqueado");
        var email = account.OwnerInvitation.Email;
        var client = factory.CreateClient();
        await UseUpAttemptsAsync(client, email);

        AssertRetryAfter(await PostLoginAsync(client, email, TestApi.Password));
        AssertRetryAfter(await PostLoginAsync(client, email, TestApi.Password));

        await factory.ExecuteSqlForEmailAsync("UPDATE login_attempts SET locked_until = now() - interval '1 second' WHERE email = @email", email);
        await factory.LoginAsync(email);
    }

    [Fact]
    public async Task Login_AttemptsDuringTheLockDoNotExtendIt()
    {
        var email = TestApi.UniqueEmail("sin-alargar");
        var client = factory.CreateClient();
        await UseUpAttemptsAsync(client, email);
        AssertRetryAfter(await PostLoginAsync(client, email, WrongPassword));
        var lockedUntil = await factory.ScalarForEmailAsync<DateTime>("SELECT locked_until FROM login_attempts WHERE email = @email", email);

        AssertRetryAfter(await PostLoginAsync(client, email, WrongPassword));

        Assert.Equal(lockedUntil, await factory.ScalarForEmailAsync<DateTime>("SELECT locked_until FROM login_attempts WHERE email = @email", email));
    }

    [Fact]
    public async Task Login_UnknownEmailIsLockedExactlyLikeAnExistingOne()
    {
        var (_, account) = await factory.NewAdminSessionAsync("Bloqueo uniforme");
        var existing = account.OwnerInvitation.Email;
        var unknown = TestApi.UniqueEmail("nadie");
        var client = factory.CreateClient();

        await UseUpAttemptsAsync(client, existing);
        await UseUpAttemptsAsync(client, unknown);
        var existingLocked = await PostLoginAsync(client, existing, WrongPassword);
        var unknownLocked = await PostLoginAsync(client, unknown, WrongPassword);

        AssertRetryAfter(existingLocked);
        AssertRetryAfter(unknownLocked);
        Assert.Equal(await existingLocked.Content.ReadFromJsonAsync<ProblemBody>(), await unknownLocked.Content.ReadFromJsonAsync<ProblemBody>());
    }

    [Fact]
    public async Task Login_UserWithPendingInvitationIsLockedLikeAnyOther()
    {
        var account = await factory.CreateClient().CreateAccountAsync("Bloqueo con invitación pendiente");
        var client = factory.CreateClient();

        await UseUpAttemptsAsync(client, account.OwnerInvitation.Email);

        AssertRetryAfter(await PostLoginAsync(client, account.OwnerInvitation.Email, WrongPassword));
    }

    [Fact]
    public async Task Login_SuccessResetsTheAttempts()
    {
        var (_, account) = await factory.NewAdminSessionAsync("Login reinicia intentos");
        var email = account.OwnerInvitation.Email;
        var client = factory.CreateClient();

        for (var round = 0; round < 2; round++)
        {
            for (var i = 0; i < LoginThrottle.MaxAttempts - 1; i++)
                await PostLoginAsync(client, email, WrongPassword);
            await factory.LoginAsync(email);
        }

        Assert.Equal(0L, await factory.ScalarForEmailAsync<long>("SELECT count(*) FROM login_attempts WHERE email = @email", email));
    }

    [Fact]
    public async Task Login_SimultaneousAttemptsCannotSlipPastTheLimit()
    {
        var (_, account) = await factory.NewAdminSessionAsync("Login en paralelo");
        var email = account.OwnerInvitation.Email;

        var responses = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => PostLoginAsync(factory.CreateClient(), email, WrongPassword)));

        Assert.Equal(LoginThrottle.MaxAttempts, responses.Count(r => r.StatusCode == HttpStatusCode.Unauthorized));
        Assert.Equal(20 - LoginThrottle.MaxAttempts, responses.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
        AssertRetryAfter(await PostLoginAsync(factory.CreateClient(), email, TestApi.Password));
    }

    [Fact]
    public async Task ReissueInvitation_RemovesTheLock()
    {
        var (admin, _) = await factory.NewAdminSessionAsync("Restablecer quita el bloqueo");
        var invited = await admin.PostAsJsonAsync("/api/users", new InviteUserRequest(TestApi.UniqueEmail("persona")));
        var invitation = (await invited.Content.ReadFromJsonAsync<InvitationResponse>())!;
        await factory.AcceptInvitationAsync(invitation.Token);
        var client = factory.CreateClient();
        await UseUpAttemptsAsync(client, invitation.Email);
        AssertRetryAfter(await PostLoginAsync(client, invitation.Email, TestApi.Password));

        var reissued = await admin.PostAsync($"/api/users/{invitation.UserId}/invitation", null);
        Assert.Equal(0L, await factory.ScalarForEmailAsync<long>("SELECT count(*) FROM login_attempts WHERE email = @email", invitation.Email));
        var newInvitation = (await reissued.Content.ReadFromJsonAsync<InvitationResponse>())!;
        await factory.AcceptInvitationAsync(newInvitation.Token);

        await factory.LoginAsync(invitation.Email);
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
