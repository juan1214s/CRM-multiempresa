namespace Crm.Application;

/// <summary>Invitación de un solo uso. Quien la recibe la usa en POST /auth/accept-invitation para fijar su contraseña.</summary>
/// <param name="UserId">Identificador del usuario invitado. Ejemplo: 3.</param>
/// <param name="Email">Email del usuario, en minúsculas. Ejemplo: "ana@tienda.com".</param>
/// <param name="Token">Token en claro. Solo aparece en esta respuesta y no se puede recuperar después. Ejemplo: "inv_Q2xhdmVTZWNyZXRh...".</param>
/// <param name="ExpiresAt">Hasta cuándo se puede usar (72 horas). Ejemplo: "2026-12-09T15:00:00+00:00".</param>
public sealed record InvitationResponse(long UserId, string Email, string Token, DateTimeOffset ExpiresAt);
