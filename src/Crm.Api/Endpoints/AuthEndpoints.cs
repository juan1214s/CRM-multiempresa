using Crm.Application;

namespace Crm.Api;

// Fuera de /api a propósito: son las rutas que se usan antes de tener sesión.
public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/auth").WithTags("Sesión");

        group.MapPost("/login", LoginAsync)
            .WithName("Login")
            .WithSummary("Inicia sesión con email y contraseña.")
            .WithDescription(
                "Si las credenciales son correctas, responde con la empresa y el usuario, y deja la cookie de sesión crm_session " +
                "(HttpOnly, SameSite=Strict, 8 horas renovables con el uso). Responde 400 si falta el email, no tiene formato válido " +
                $"o la contraseña está vacía o supera {Crm.Domain.User.PasswordMaxLength} caracteres. Cualquier fallo de credenciales responde el mismo 401, " +
                $"sin decir si el email existe. Tras {Crm.Domain.LoginThrottle.MaxAttempts} intentos sin éxito, el email queda bloqueado " +
                $"{Crm.Domain.LoginThrottle.LockoutDuration.TotalMinutes:0} minutos y responde 429 con el encabezado Retry-After (en segundos), " +
                "tenga cuenta o no. Los intentos durante el bloqueo no lo alargan. Además, cada IP tiene un límite de peticiones por minuto " +
                "(RateLimiting:AnonymousIp, 10 por defecto) sin importar el email: al superarlo también responde 429 con Retry-After. No levanta eventos.")
            .RequireRateLimiting(RateLimitingExtensions.AnonymousIpPolicy)
            .Produces<CurrentAccountResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        // Con el cast: si no, solo recibe HttpContext y el compilador lo toma como RequestDelegate.
        group.MapPost("/logout", (Func<HttpContext, Task<IResult>>)LogoutAsync)
            .WithName("Logout")
            .WithSummary("Cierra la sesión de este navegador.")
            .WithDescription("Borra la cookie de sesión. Responde 204 aunque no hubiera sesión. No levanta eventos.")
            .Produces(StatusCodes.Status204NoContent);

        group.MapPost("/accept-invitation", AcceptInvitationAsync)
            .WithName("AcceptInvitation")
            .WithSummary("Acepta una invitación, fija la contraseña e inicia sesión.")
            .WithDescription(
                "El token es de un solo uso y vence a las 72 horas. La contraseña debe tener entre 12 y 128 caracteres. " +
                "Si todo es correcto, deja la cookie de sesión igual que el login. Tiene el mismo límite por IP que el login: " +
                "al superarlo responde 429 con Retry-After. No levanta eventos.")
            .RequireRateLimiting(RateLimitingExtensions.AnonymousIpPolicy)
            .Produces<CurrentAccountResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        app.MapPost("/api/me/password", ChangePasswordAsync)
            .WithTags("Sesión")
            .WithName("ChangePassword")
            .WithSummary("Cambia la contraseña del usuario de la sesión.")
            .WithDescription(
                "Exige sesión: una API key no tiene contraseña. Cierra las demás sesiones abiertas del usuario y renueva la actual. No levanta eventos.")
            .RequireUserSession()
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return app;
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request, HttpContext context, AuthService auth, CancellationToken cancellationToken)
    {
        var result = await auth.LoginAsync(request, ClientAddress.Of(context), cancellationToken);
        if (result is null)
            return ApiProblem.Result(StatusCodes.Status401Unauthorized, "Email o contraseña incorrectos.");

        await SessionCookie.SignInAsync(context, result.Session);
        return Results.Ok(result.Me);
    }

    private static async Task<IResult> LogoutAsync(HttpContext context)
    {
        await SessionCookie.SignOutAsync(context);
        return Results.NoContent();
    }

    private static async Task<IResult> AcceptInvitationAsync(
        AcceptInvitationRequest request, HttpContext context, AuthService auth, CancellationToken cancellationToken)
    {
        var result = await auth.AcceptInvitationAsync(request, ClientAddress.Of(context), cancellationToken);
        await SessionCookie.SignInAsync(context, result.Session);
        return Results.Ok(result.Me);
    }

    private static async Task<IResult> ChangePasswordAsync(
        ChangePasswordRequest request, HttpContext context, AuthService auth, CancellationToken cancellationToken)
    {
        var session = await auth.ChangePasswordAsync(request, cancellationToken);
        await SessionCookie.SignInAsync(context, session);
        return Results.NoContent();
    }
}
