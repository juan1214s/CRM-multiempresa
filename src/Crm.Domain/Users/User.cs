namespace Crm.Domain;

// Una persona que entra al CRM con email y contraseña. Pertenece a una sola empresa
// y el email es único en todo el sistema, así el login no necesita elegir empresa.
// La contraseña en claro nunca llega aquí: el dominio recibe el hash ya calculado.
public sealed class User : Entity, IAccountScoped
{
    public const int EmailMaxLength = Text.EmailMaxLength;
    public const int PasswordMinLength = 12;
    public const int PasswordMaxLength = 128;
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan InvitationLifetime = TimeSpan.FromHours(72);

    private User() { }

    public long AccountId { get; private set; }
    public Account Account { get; private set; } = null!;
    public string Email { get; private set; } = null!;
    public string? PasswordHash { get; private set; }
    public UserRole Role { get; private set; }
    public bool Active { get; private set; }
    public string? InvitationTokenHash { get; private set; }
    public DateTimeOffset? InvitationExpiresAt { get; private set; }
    public int FailedLoginCount { get; private set; }
    public DateTimeOffset? LockedUntil { get; private set; }
    public DateTimeOffset? LastLoginAt { get; private set; }

    // Va dentro de la cookie de sesión. Al cambiarlo, todas las sesiones abiertas del usuario
    // dejan de valer en su siguiente petición: así actúan al instante desactivar, cambiar el rol
    // o la contraseña, aunque la cookie siga sin vencer.
    public int SessionVersion { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public bool InvitationPending => PasswordHash is null;

    // Recibe la cuenta y no su Id: el primer admin nace en el mismo guardado que su empresa.
    public static User Invite(Account account, string email, UserRole role, string invitationTokenHash, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(account);
        var user = new User
        {
            Account = account,
            AccountId = account.Id,
            Email = Text.Email(email),
            Role = role,
            Active = true,
            CreatedAt = now
        };
        user.SetInvitation(invitationTokenHash, now);
        return user;
    }

    // Se valida aquí y no en el hasher: es una regla del negocio, no del algoritmo.
    // Solo longitud, sin exigir mayúsculas ni símbolos (criterio NIST 800-63B): las reglas de
    // composición empujan a contraseñas cortas y predecibles como "Clave2026!".
    public static void EnsureValidPassword(string? password)
    {
        if (password is null || password.Length < PasswordMinLength || password.Length > PasswordMaxLength)
            throw new DomainException(
                $"La contraseña debe tener entre {PasswordMinLength} y {PasswordMaxLength} caracteres.");
    }

    public void AcceptInvitation(string passwordHash, DateTimeOffset now)
    {
        if (!Active || InvitationTokenHash is null || InvitationExpiresAt is null || InvitationExpiresAt <= now)
            throw new DomainException("La invitación no es válida o ya venció.");

        SetPasswordHash(passwordHash);
        InvitationTokenHash = null;
        InvitationExpiresAt = null;
        ClearLockout();
    }

    // Sirve para reenviar una invitación vencida y también como "restablecer contraseña"
    // hecho por un admin: no hay envío de correos, así que el admin entrega el nuevo enlace.
    // Anula la contraseña actual y cierra las sesiones abiertas.
    public void ReissueInvitation(string invitationTokenHash, DateTimeOffset now)
    {
        if (!Active)
            throw new DomainException("El usuario está desactivado: actívalo antes de enviarle una invitación.");

        PasswordHash = null;
        SetInvitation(invitationTokenHash, now);
        ClearLockout();
        SessionVersion++;
    }

    public void ChangePassword(string passwordHash)
    {
        if (InvitationPending)
            throw new DomainException("El usuario todavía no ha aceptado su invitación.");
        SetPasswordHash(passwordHash);
        SessionVersion++;
    }

    public void ChangeRole(UserRole role)
    {
        if (role == Role)
            return;
        Role = role;
        SessionVersion++;
    }

    public void Deactivate()
    {
        if (!Active)
            return;
        Active = false;
        SessionVersion++;
    }

    public void Activate() => Active = true;

    public bool IsLockedOut(DateTimeOffset now) => LockedUntil > now;

    public bool CanLogIn(DateTimeOffset now) => Active && !InvitationPending && !IsLockedOut(now);

    // Tras varios fallos seguidos la cuenta se bloquea un rato: frena a quien prueba contraseñas
    // contra un email concreto. Al bloquear se reinicia el contador para el siguiente ciclo.
    public void RegisterFailedLogin(DateTimeOffset now)
    {
        if (IsLockedOut(now))
            return;

        FailedLoginCount++;
        if (FailedLoginCount >= MaxFailedLogins)
        {
            LockedUntil = now + LockoutDuration;
            FailedLoginCount = 0;
        }
    }

    public void RegisterLogin(DateTimeOffset now)
    {
        ClearLockout();
        LastLoginAt = now;
    }

    private void SetInvitation(string invitationTokenHash, DateTimeOffset now)
    {
        if (invitationTokenHash is not { Length: 64 })
            throw new DomainException("El hash de la invitación debe ser SHA-256 en hexadecimal.");
        InvitationTokenHash = invitationTokenHash;
        InvitationExpiresAt = now + InvitationLifetime;
    }

    private void SetPasswordHash(string passwordHash)
    {
        if (string.IsNullOrWhiteSpace(passwordHash))
            throw new DomainException("El hash de la contraseña es obligatorio.");
        PasswordHash = passwordHash;
    }

    private void ClearLockout()
    {
        FailedLoginCount = 0;
        LockedUntil = null;
    }
}
