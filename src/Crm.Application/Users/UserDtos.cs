using Crm.Domain;

namespace Crm.Application;

/// <summary>Invitación de un solo uso. Quien la recibe la usa en POST /auth/accept-invitation para fijar su contraseña.</summary>
/// <param name="UserId">Identificador del usuario invitado. Ejemplo: 3.</param>
/// <param name="Email">Email del usuario, en minúsculas. Ejemplo: "ana@tienda.com".</param>
/// <param name="Token">Token en claro. Solo aparece en esta respuesta y no se puede recuperar después. Ejemplo: "inv_Q2xhdmVTZWNyZXRh...".</param>
/// <param name="ExpiresAt">Hasta cuándo se puede usar (72 horas). Ejemplo: "2026-12-09T15:00:00+00:00".</param>
public sealed record InvitationResponse(long UserId, string Email, string Token, DateTimeOffset ExpiresAt);

/// <summary>Credenciales para iniciar sesión.</summary>
/// <param name="Email">Email del usuario. No distingue mayúsculas. Ejemplo: "ana@tienda.com".</param>
/// <param name="Password">Contraseña. Ejemplo: "una frase larga y fácil de recordar".</param>
public sealed record LoginRequest(string? Email, string? Password);

/// <summary>Token de invitación y la contraseña que tendrá el usuario.</summary>
/// <param name="Token">Token recibido en la invitación. Ejemplo: "inv_Q2xhdmVTZWNyZXRh...".</param>
/// <param name="Password">Contraseña nueva, de 12 a 128 caracteres. Ejemplo: "una frase larga y fácil de recordar".</param>
public sealed record AcceptInvitationRequest(string? Token, string? Password);

/// <summary>Cambio de contraseña del usuario con sesión.</summary>
/// <param name="CurrentPassword">Contraseña actual.</param>
/// <param name="NewPassword">Contraseña nueva, de 12 a 128 caracteres.</param>
public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

/// <summary>Usuario de la sesión.</summary>
/// <param name="Id">Identificador del usuario. Ejemplo: 3.</param>
/// <param name="Email">Email del usuario. Ejemplo: "ana@tienda.com".</param>
/// <param name="Role">admin o member. Ejemplo: "admin".</param>
public sealed record CurrentUserResponse(long Id, string Email, string Role);

/// <summary>Persona a la que se le da acceso a la empresa.</summary>
/// <param name="Email">Email de la persona. Obligatorio y único en todo el sistema. Ejemplo: "ana@tienda.com".</param>
/// <param name="Role">admin o member. Opcional, member por defecto. Ejemplo: "member".</param>
public sealed record InviteUserRequest(string? Email, string? Role = null);

/// <summary>Cambios sobre un usuario. Los campos que no se envían no cambian.</summary>
/// <param name="Role">admin o member. Ejemplo: "admin".</param>
/// <param name="Active">false le quita el acceso al instante; true se lo devuelve. Ejemplo: false.</param>
public sealed record UpdateUserRequest(string? Role = null, bool? Active = null);

/// <summary>Usuario de la empresa.</summary>
/// <param name="Id">Identificador del usuario. Ejemplo: 3.</param>
/// <param name="Email">Email del usuario. Ejemplo: "ana@tienda.com".</param>
/// <param name="Role">admin o member.</param>
/// <param name="Active">Si puede entrar.</param>
/// <param name="InvitationPending">true mientras no haya aceptado su invitación y fijado contraseña.</param>
/// <param name="LastLoginAt">Último inicio de sesión. Null si nunca entró.</param>
/// <param name="LastLoginIp">IP desde la que inició sesión la última vez (IPv4 o IPv6). Null si nunca entró. Ejemplo: "203.0.113.5".</param>
/// <param name="CreatedAt">Fecha en que se le invitó.</param>
public sealed record UserResponse(
    long Id, string Email, string Role, bool Active, bool InvitationPending, DateTimeOffset? LastLoginAt, string? LastLoginIp,
    DateTimeOffset CreatedAt);

// Lo que el middleware necesita para dar por buena una petición con cookie de sesión.
public sealed record UserSession(long UserId, long AccountId, UserRole Role, int SessionVersion);

public sealed record LoginResult(UserSession Session, CurrentAccountResponse Me);
