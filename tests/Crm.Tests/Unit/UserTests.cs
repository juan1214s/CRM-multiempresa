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
        Assert.False(user.CanLogIn(Now));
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
        Assert.True(user.CanLogIn(Now.AddHours(1)));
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
        Assert.False(user.CanLogIn(Now.AddDays(10)));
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
        Assert.False(user.CanLogIn(Now));
        Assert.Equal(version + 1, user.SessionVersion);

        user.Activate();
        Assert.True(user.CanLogIn(Now));
    }

    [Fact]
    public void RegisterFailedLogin_LocksAfterMaxAttemptsAndUnlocksAfterDuration()
    {
        var user = NewActive();

        for (var i = 0; i < User.MaxFailedLogins - 1; i++)
            user.RegisterFailedLogin(Now);
        Assert.False(user.IsLockedOut(Now));

        user.RegisterFailedLogin(Now);
        Assert.True(user.IsLockedOut(Now));
        Assert.False(user.CanLogIn(Now));
        Assert.False(user.IsLockedOut(Now + User.LockoutDuration));
        Assert.True(user.CanLogIn(Now + User.LockoutDuration));
    }

    [Fact]
    public void RegisterFailedLogin_WhileLockedDoesNotExtendTheLock()
    {
        var user = NewActive();
        for (var i = 0; i < User.MaxFailedLogins; i++)
            user.RegisterFailedLogin(Now);
        var lockedUntil = user.LockedUntil;

        user.RegisterFailedLogin(Now.AddMinutes(5));

        Assert.Equal(lockedUntil, user.LockedUntil);
    }

    [Fact]
    public void RegisterLogin_ResetsFailuresAndRecordsTime()
    {
        var user = NewActive();
        user.RegisterFailedLogin(Now);

        user.RegisterLogin(Now.AddMinutes(1));

        Assert.Equal(0, user.FailedLoginCount);
        Assert.Equal(Now.AddMinutes(1), user.LastLoginAt);
    }
}
