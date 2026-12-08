using Crm.Domain;
using Microsoft.Extensions.Logging;

namespace Crm.Application;

// Gestión de las personas de la empresa. Los endpoints exigen sesión de admin;
// el servicio solo trabaja con la cuenta actual, a través del filtro global.
public sealed class UserService(
    IAccountRepository accounts,
    IUserRepository users,
    ILoginAttemptRepository loginAttempts,
    IApiKeyHasher hasher,
    IUnitOfWork unitOfWork,
    ICurrentAccount currentAccount,
    ICurrentUser currentUser,
    TimeProvider clock,
    ILogger<UserService> logger)
{
    private const string RoleError = "El rol debe ser admin o member.";

    public async Task<IReadOnlyList<UserResponse>> ListAsync(CancellationToken cancellationToken = default) =>
        (await users.ListAsync(cancellationToken)).Select(ToResponse).ToList();

    public async Task<InvitationResponse> InviteAsync(InviteUserRequest request, CancellationToken cancellationToken = default)
    {
        var role = request.Role is null ? UserRole.Member : EnumText.Parse<UserRole>(request.Role, RoleError);
        var account = await accounts.GetByIdAsync(currentAccount.AccountId, cancellationToken)
            ?? throw new NotFoundException("La cuenta no existe.");

        var (user, token) = Invitations.Create(hasher, account, request.Email!, role, clock.GetUtcNow());
        await Invitations.EnsureEmailIsFreeAsync(users, user.Email, cancellationToken);

        users.Add(user);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        AppLog.UserInvited(logger, user.Email, EnumText.ToText(user.Role), user.Id, currentUser.UserId, currentAccount.AccountId);
        return Invitations.ToResponse(user, token);
    }

    public async Task<UserResponse> UpdateAsync(long id, UpdateUserRequest request, CancellationToken cancellationToken = default)
    {
        var user = await GetAsync(id, cancellationToken);
        var newRole = request.Role is null ? user.Role : EnumText.Parse<UserRole>(request.Role, RoleError);
        var newActive = request.Active ?? user.Active;
        var (oldRole, oldActive) = (user.Role, user.Active);

        // Sin al menos un admin activo, nadie podría volver a crear keys ni invitar a nadie.
        var losesAdmin = user is { Active: true, Role: UserRole.Admin } && (newRole != UserRole.Admin || !newActive);
        if (losesAdmin && await users.CountActiveAdminsAsync(cancellationToken) <= 1)
            throw new ConflictException("La empresa debe conservar al menos un administrador activo.");

        user.ChangeRole(newRole);
        if (newActive)
            user.Activate();
        else
            user.Deactivate();

        await unitOfWork.SaveChangesAsync(cancellationToken);
        AppLog.UserUpdated(logger, user.Id, user.Email, EnumText.ToText(oldRole), oldActive,
            EnumText.ToText(user.Role), user.Active, currentUser.UserId, currentAccount.AccountId);
        return ToResponse(user);
    }

    public async Task<InvitationResponse> ReissueInvitationAsync(long id, CancellationToken cancellationToken = default)
    {
        var user = await GetAsync(id, cancellationToken);
        var token = hasher.Generate(Invitations.TokenPrefix);

        user.ReissueInvitation(token.Hash, clock.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        // Restablecer el acceso también quita el bloqueo por intentos fallidos.
        await loginAttempts.ResetAsync(user.Email, cancellationToken);
        AppLog.InvitationReissued(logger, user.Email, user.Id, currentUser.UserId, currentAccount.AccountId);
        return Invitations.ToResponse(user, token);
    }

    private async Task<User> GetAsync(long id, CancellationToken cancellationToken) =>
        await users.GetByIdAsync(id, cancellationToken) ?? throw new NotFoundException("El usuario no existe.");

    private static UserResponse ToResponse(User u) =>
        new(u.Id, u.Email, EnumText.ToText(u.Role), u.Active, u.InvitationPending, u.LastLoginAt, u.LastLoginIp?.ToString(), u.CreatedAt);
}
