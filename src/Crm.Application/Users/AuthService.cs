using Crm.Domain;

namespace Crm.Application;

public sealed class AuthService(
    IUserRepository users,
    ILoginAttemptRepository loginAttempts,
    IPasswordHasher passwordHasher,
    IApiKeyHasher tokenHasher,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider clock)
{
    // Se verifica contra este hash cuando el email no existe, para que la respuesta tarde lo mismo
    // que con un email real: si no, midiendo el tiempo se podría saber qué emails tienen cuenta.
    private static string? _dummyHash;

    // Tres salidas:
    // - DomainException (400) si la petición está mal formada: eso no revela nada de la base;
    // - TooManyAttemptsException (429) si el email agotó sus intentos, exista o no;
    // - null (401) para todo lo demás (email desconocido, contraseña errónea, desactivado,
    //   invitación pendiente): distinguirlos daría pistas a quien prueba credenciales.
    public async Task<LoginResult?> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        var email = User.NormalizeEmail(request.Email);
        User.EnsureLoginPassword(request.Password);
        var password = request.Password!;
        var now = clock.GetUtcNow();

        // Se cuenta antes de buscar al usuario y de verificar: así el bloqueo es igual para
        // emails con y sin cuenta, y los intentos simultáneos no se cuelan.
        var lockedUntil = await loginAttempts.RegisterAttemptAsync(email, now, cancellationToken);
        if (lockedUntil is not null)
            throw new TooManyAttemptsException(lockedUntil.Value);

        var user = await users.FindByEmailAsync(email, cancellationToken);
        if (user is null || !user.CanLogIn())
        {
            passwordHasher.Verify(_dummyHash ??= passwordHasher.Hash("contraseña de relleno"), password);
            return null;
        }

        if (!passwordHasher.Verify(user.PasswordHash!, password))
            return null;

        user.RegisterLogin(now);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await loginAttempts.ResetAsync(email, cancellationToken);
        return ToResult(user);
    }

    public async Task<LoginResult> AcceptInvitationAsync(AcceptInvitationRequest request, CancellationToken cancellationToken = default)
    {
        User.EnsureValidPassword(request.Password);
        var user = string.IsNullOrWhiteSpace(request.Token)
            ? null
            : await users.FindByInvitationTokenHashAsync(tokenHasher.Hash(request.Token.Trim()), cancellationToken);
        if (user is null)
            throw new DomainException("La invitación no es válida o ya venció.");

        var now = clock.GetUtcNow();
        user.AcceptInvitation(passwordHasher.Hash(request.Password!), now);
        user.RegisterLogin(now);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        // Una contraseña recién fijada empieza sin intentos fallidos acumulados.
        await loginAttempts.ResetAsync(user.Email, cancellationToken);
        return ToResult(user);
    }

    // Se llama en cada petición con cookie: así desactivar a alguien o cambiarle el rol
    // tiene efecto en su siguiente petición, sin esperar a que la cookie venza.
    public async Task<UserSession?> ValidateSessionAsync(long userId, long accountId, int sessionVersion, CancellationToken cancellationToken = default)
    {
        var user = await users.FindForSessionAsync(userId, cancellationToken);
        return user is { Active: true } && user.AccountId == accountId && user.SessionVersion == sessionVersion
            ? ToSession(user)
            : null;
    }

    // Devuelve la sesión nueva: el cambio sube SessionVersion, así que las demás sesiones
    // del usuario se cierran y la actual se renueva con la versión nueva.
    public async Task<UserSession> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken cancellationToken = default)
    {
        var user = await users.GetByIdAsync(currentUser.UserId ?? 0, cancellationToken)
            ?? throw new NotFoundException("El usuario no existe.");
        if (user.PasswordHash is null || !passwordHasher.Verify(user.PasswordHash, request.CurrentPassword ?? ""))
            throw new DomainException("La contraseña actual no es correcta.");
        User.EnsureValidPassword(request.NewPassword);

        user.ChangePassword(passwordHasher.Hash(request.NewPassword!));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToSession(user);
    }

    internal static CurrentUserResponse ToResponse(User user) => new(user.Id, user.Email, EnumText.ToText(user.Role));

    private static UserSession ToSession(User user) => new(user.Id, user.AccountId, user.Role, user.SessionVersion);

    private static LoginResult ToResult(User user) => new(
        ToSession(user),
        new CurrentAccountResponse(user.Account.Id, user.Account.Name, user.Account.Currency, ToResponse(user)));
}
