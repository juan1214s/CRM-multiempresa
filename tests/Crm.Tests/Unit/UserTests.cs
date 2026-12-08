using Crm.Domain;

namespace Crm.Tests;

public class UserTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 15, 0, 0, TimeSpan.Zero);
    private static readonly string TokenHash = new('a', 64);
    private static readonly string OtherTokenHash = new('b', 64);

    private static User NewInvited(UserRole role = UserRole.Member) =>
        User.Invite(Account.Create("Aurora"), "  Ana@Correo.COM ", role, TokenHash, Now);

    private static User NewActive(UserRole role = UserRole.Member)
    {
        var user = NewInvited(role);
        user.AcceptInvitation("hash-de-la-clave", Now);
        return user;
    }

    [Fact]
    public void Invite_NormalizesEmailAndStartsPendingWithExpiringInvitation()
    {
        var user = NewInvited(UserRole.Admin);

        Assert.Equal("ana@correo.com", user.Email);
        Assert.Equal(UserRole.Admin, user.Role);
        Assert.True(user.Active);
        Assert.True(user.InvitationPending);
        Assert.Null(user.PasswordHash);
        Assert.Equal(TokenHash, user.InvitationTokenHash);
        Assert.Equal(Now + User.InvitationLifetime, user.InvitationExpiresAt);
        Assert.False(user.CanLogIn());
    }

    [Theory]
    [InlineData("")]
    [InlineData("sin-arroba")]
    public void Invite_RejectsInvalidEmail(string email)
    {
        Assert.Throws<DomainException>(() => User.Invite(Account.Create("Aurora"), email, UserRole.Member, TokenHash, Now));
    }

    [Fact]
    public void Invite_RejectsTokenHashThatIsNotSha256Hex()
    {
        Assert.Throws<DomainException>(() => User.Invite(Account.Create("Aurora"), "ana@correo.com", UserRole.Member, "corto", Now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("corta")]
    [InlineData("12345678901")]
    public void EnsureValidPassword_RejectsShortPasswords(string? password)
    {
        Assert.Throws<DomainException>(() => User.EnsureValidPassword(password));
    }

    [Fact]
    public void EnsureValidPassword_RejectsTooLongAndAcceptsLimits()
    {
        Assert.Throws<DomainException>(() => User.EnsureValidPassword(new string('x', User.PasswordMaxLength + 1)));
        User.EnsureValidPassword(new string('x', User.PasswordMinLength));
        User.EnsureValidPassword(new string('x', User.PasswordMaxLength));
    }

    [Fact]
    public void AcceptInvitation_SetsPasswordAndConsumesToken()
    {
        var user = NewInvited();

        user.AcceptInvitation("hash-de-la-clave", Now.AddHours(1));

        Assert.False(user.InvitationPending);
        Assert.Equal("hash-de-la-clave", user.PasswordHash);
        Assert.Null(user.InvitationTokenHash);
        Assert.Null(user.InvitationExpiresAt);
        Assert.True(user.CanLogIn());
    }

    [Fact]
    public void AcceptInvitation_FailsWhenExpired()
    {
        var user = NewInvited();

        Assert.Throws<DomainException>(() => user.AcceptInvitation("hash", Now + User.InvitationLifetime));
    }

    [Fact]
    public void AcceptInvitation_FailsWhenAlreadyUsed()
    {
        var user = NewActive();

        Assert.Throws<DomainException>(() => user.AcceptInvitation("otro-hash", Now));
    }

    [Fact]
    public void AcceptInvitation_FailsWhenUserIsDeactivated()
    {
        var user = NewInvited();
        user.Deactivate();

        Assert.Throws<DomainException>(() => user.AcceptInvitation("hash", Now));
    }

    [Fact]
    public void ReissueInvitation_ClearsPasswordAndInvalidatesSessions()
    {
        var user = NewActive();
        var version = user.SessionVersion;

        user.ReissueInvitation(OtherTokenHash, Now.AddDays(10));

        Assert.True(user.InvitationPending);
        Assert.Equal(OtherTokenHash, user.InvitationTokenHash);
        Assert.Equal(Now.AddDays(10) + User.InvitationLifetime, user.InvitationExpiresAt);
        Assert.Equal(version + 1, user.SessionVersion);
        Assert.False(user.CanLogIn());
    }

    [Fact]
    public void ReissueInvitation_FailsForDeactivatedUser()
    {
        var user = NewActive();
        user.Deactivate();

        Assert.Throws<DomainException>(() => user.ReissueInvitation(OtherTokenHash, Now));
    }

    [Fact]
    public void ChangePassword_InvalidatesSessionsAndRequiresAcceptedInvitation()
    {
        Assert.Throws<DomainException>(() => NewInvited().ChangePassword("nuevo"));

        var user = NewActive();
        var version = user.SessionVersion;
        user.ChangePassword("nuevo");

        Assert.Equal("nuevo", user.PasswordHash);
        Assert.Equal(version + 1, user.SessionVersion);
    }

    [Fact]
    public void ChangeRole_InvalidatesSessionsOnlyWhenRoleChanges()
    {
        var user = NewActive(UserRole.Member);
        var version = user.SessionVersion;

        user.ChangeRole(UserRole.Member);
        Assert.Equal(version, user.SessionVersion);

        user.ChangeRole(UserRole.Admin);
        Assert.Equal(UserRole.Admin, user.Role);
        Assert.Equal(version + 1, user.SessionVersion);
    }

    [Fact]
    public void Deactivate_BlocksLoginAndInvalidatesSessions_ActivateRestoresIt()
    {
        var user = NewActive();
        var version = user.SessionVersion;

        user.Deactivate();
        Assert.False(user.CanLogIn());
        Assert.Equal(version + 1, user.SessionVersion);

        user.Activate();
        Assert.True(user.CanLogIn());
    }

    [Fact]
    public void RegisterLogin_RecordsTimeAndIp()
    {
        var user = NewActive();

        user.RegisterLogin(Now.AddMinutes(1), System.Net.IPAddress.Parse("203.0.113.5"));

        Assert.Equal(Now.AddMinutes(1), user.LastLoginAt);
        Assert.Equal(System.Net.IPAddress.Parse("203.0.113.5"), user.LastLoginIp);
    }

    [Fact]
    public void NormalizeEmail_TrimsAndLowercases()
    {
        Assert.Equal("ana@correo.com", User.NormalizeEmail("  Ana@Correo.COM "));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("sin-arroba")]
    public void NormalizeEmail_RejectsMissingOrMalformedEmail(string? email)
    {
        Assert.Throws<DomainException>(() => User.NormalizeEmail(email));
    }

    [Fact]
    public void EnsureLoginPassword_RejectsEmptyAndTooLongButNotShort()
    {
        Assert.Throws<DomainException>(() => User.EnsureLoginPassword(null));
        Assert.Throws<DomainException>(() => User.EnsureLoginPassword(""));
        Assert.Throws<DomainException>(() => User.EnsureLoginPassword(new string('x', User.PasswordMaxLength + 1)));
        User.EnsureLoginPassword("corta");
        User.EnsureLoginPassword(new string('x', User.PasswordMaxLength));
    }
}
