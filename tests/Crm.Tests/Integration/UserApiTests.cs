using System.Net;
using System.Net.Http.Json;
using Crm.Application;

namespace Crm.Tests;

[Collection(IntegrationCollection.Name)]
public class UserApiTests(CrmApiFactory factory)
{
    private static async Task<InvitationResponse> InviteAsync(HttpClient admin, string? role = null, string? email = null)
    {
        var response = await admin.PostAsJsonAsync("/api/users", new InviteUserRequest(email ?? TestApi.UniqueEmail("persona"), role));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<InvitationResponse>())!;
    }

    private static Task<HttpResponseMessage> PatchAsync(HttpClient client, long id, UpdateUserRequest request) =>
        client.PatchAsJsonAsync($"/api/users/{id}", request);

    [Fact]
    public async Task Invite_CreatesMemberWhoCanAcceptAndUseTheCrmOfTheSameAccount()
    {
        var (admin, account) = await factory.NewAdminSessionAsync("Usuarios: invitar");

        var invitation = await InviteAsync(admin);
        Assert.StartsWith("inv_", invitation.Token);

        var member = await factory.AcceptInvitationAsync(invitation.Token);
        var me = await member.GetFromJsonAsync<CurrentAccountResponse>("/api/me");
        Assert.Equal(account.AccountId, me!.AccountId);
        Assert.Equal("member", me.User!.Role);
        Assert.Equal(HttpStatusCode.Created,
            (await member.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(TestApi.UniqueEmail()))).StatusCode);
    }

    [Fact]
    public async Task List_ShowsEveryUserWithStatus()
    {
        var (admin, account) = await factory.NewAdminSessionAsync("Usuarios: listar");
        var invitation = await InviteAsync(admin, "admin");

        var users = (await admin.GetFromJsonAsync<List<UserResponse>>("/api/users"))!;

        Assert.Equal(2, users.Count);
        var owner = Assert.Single(users, u => u.Id == account.OwnerInvitation.UserId);
        Assert.False(owner.InvitationPending);
        Assert.NotNull(owner.LastLoginAt);
        var invited = Assert.Single(users, u => u.Id == invitation.UserId);
        Assert.Equal("admin", invited.Role);
        Assert.True(invited.InvitationPending);
        Assert.True(invited.Active);
    }

    [Theory]
    [InlineData("sin-arroba", null)]
    [InlineData(null, null)]
    [InlineData("valido@correo.com", "jefe")]
    [InlineData("valido@correo.com", "1")]
    public async Task Invite_WithInvalidData_Returns400(string? email, string? role)
    {
        var (admin, _) = await factory.NewAdminSessionAsync("Usuarios: inválidos");

        var response = await admin.PostAsJsonAsync("/api/users", new InviteUserRequest(email, role));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Invite_EmailUsedInAnyAccount_Returns409()
    {
        var (admin, _) = await factory.NewAdminSessionAsync("Usuarios: email repetido");
        var (_, other) = await factory.NewAdminSessionAsync("Usuarios: dueña del email");

        var response = await admin.PostAsJsonAsync("/api/users", new InviteUserRequest(other.OwnerInvitation.Email.ToUpperInvariant()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Deactivate_ClosesTheUserSessionsAndBlocksLogin_ActivateRestoresAccess()
    {
        var (admin, _) = await factory.NewAdminSessionAsync("Usuarios: desactivar");
        var invitation = await InviteAsync(admin);
        var member = await factory.AcceptInvitationAsync(invitation.Token);

        var response = await PatchAsync(admin, invitation.UserId, new UpdateUserRequest(Active: false));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await response.Content.ReadFromJsonAsync<UserResponse>())!.Active);
        Assert.Equal(HttpStatusCode.Unauthorized, (await member.GetAsync("/api/me")).StatusCode);
        var login = await factory.CreateClient().PostAsJsonAsync("/auth/login", new LoginRequest(invitation.Email, TestApi.Password));
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);

        await PatchAsync(admin, invitation.UserId, new UpdateUserRequest(Active: true));
        await factory.LoginAsync(invitation.Email);
    }

    [Fact]
    public async Task ChangeRole_TakesEffectOnTheNextRequest()
    {
        var (admin, _) = await factory.NewAdminSessionAsync("Usuarios: rol");
        var invitation = await InviteAsync(admin);
        var member = await factory.AcceptInvitationAsync(invitation.Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/users")).StatusCode);

        var response = await PatchAsync(admin, invitation.UserId, new UpdateUserRequest(Role: "admin"));

        Assert.Equal("admin", (await response.Content.ReadFromJsonAsync<UserResponse>())!.Role);
        // Cambiar el rol cierra sus sesiones: vuelve a entrar y ya es admin.
        Assert.Equal(HttpStatusCode.Unauthorized, (await member.GetAsync("/api/me")).StatusCode);
        var promoted = await factory.LoginAsync(invitation.Email);
        Assert.Equal(HttpStatusCode.OK, (await promoted.GetAsync("/api/users")).StatusCode);
    }

    [Fact]
    public async Task TheLastActiveAdmin_CannotBeDemotedOrDeactivated()
    {
        var (admin, account) = await factory.NewAdminSessionAsync("Usuarios: último admin");
        var ownerId = account.OwnerInvitation.UserId;

        Assert.Equal(HttpStatusCode.Conflict, (await PatchAsync(admin, ownerId, new UpdateUserRequest(Role: "member"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await PatchAsync(admin, ownerId, new UpdateUserRequest(Active: false))).StatusCode);

        // Con otro admin activo, sí se puede.
        var second = await InviteAsync(admin, "admin");
        await factory.AcceptInvitationAsync(second.Token);
        Assert.Equal(HttpStatusCode.OK, (await PatchAsync(admin, ownerId, new UpdateUserRequest(Role: "member"))).StatusCode);
    }

    [Fact]
    public async Task ReissueInvitation_ResetsThePasswordAndClosesSessions()
    {
        var (admin, _) = await factory.NewAdminSessionAsync("Usuarios: restablecer");
        var invitation = await InviteAsync(admin);
        var member = await factory.AcceptInvitationAsync(invitation.Token);

        var response = await admin.PostAsync($"/api/users/{invitation.UserId}/invitation", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var renewed = (await response.Content.ReadFromJsonAsync<InvitationResponse>())!;
        Assert.NotEqual(invitation.Token, renewed.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await member.GetAsync("/api/me")).StatusCode);
        var oldPassword = await factory.CreateClient().PostAsJsonAsync("/auth/login", new LoginRequest(invitation.Email, TestApi.Password));
        Assert.Equal(HttpStatusCode.Unauthorized, oldPassword.StatusCode);

        await factory.AcceptInvitationAsync(renewed.Token, "una clave nueva y larga");
        await factory.LoginAsync(invitation.Email, "una clave nueva y larga");
    }

    [Fact]
    public async Task ReissueInvitation_ForDeactivatedUser_Returns400()
    {
        var (admin, _) = await factory.NewAdminSessionAsync("Usuarios: reinvitar desactivado");
        var invitation = await InviteAsync(admin);
        await PatchAsync(admin, invitation.UserId, new UpdateUserRequest(Active: false));

        var response = await admin.PostAsync($"/api/users/{invitation.UserId}/invitation", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UsersOfAnotherAccount_AreInvisibleAndUntouchable()
    {
        var (admin, _) = await factory.NewAdminSessionAsync("Usuarios: aislamiento A");
        var (_, other) = await factory.NewAdminSessionAsync("Usuarios: aislamiento B");
        var otherOwner = other.OwnerInvitation.UserId;

        var users = (await admin.GetFromJsonAsync<List<UserResponse>>("/api/users"))!;
        Assert.DoesNotContain(users, u => u.Id == otherOwner);
        Assert.Equal(HttpStatusCode.NotFound, (await PatchAsync(admin, otherOwner, new UpdateUserRequest(Active: false))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"/api/users/{otherOwner}/invitation", null)).StatusCode);
        await factory.LoginAsync(other.OwnerInvitation.Email);
    }

    [Fact]
    public async Task Member_CannotManageUsers()
    {
        var (admin, _) = await factory.NewAdminSessionAsync("Usuarios: miembro");
        var member = await factory.AcceptInvitationAsync((await InviteAsync(admin)).Token);

        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await member.PostAsJsonAsync("/api/users", new InviteUserRequest(TestApi.UniqueEmail()))).StatusCode);
    }

    [Fact]
    public async Task ApiKey_CannotManageUsers()
    {
        var account = await factory.CreateClient().CreateAccountAsync("Usuarios: con API key");
        var api = factory.ForAccount(account.ApiKey);

        Assert.Equal(HttpStatusCode.Forbidden, (await api.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await api.PostAsJsonAsync("/api/users", new InviteUserRequest(TestApi.UniqueEmail()))).StatusCode);
    }
}
