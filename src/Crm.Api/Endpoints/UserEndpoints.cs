using Crm.Application;

namespace Crm.Api;

public static class UserEndpoints
{
    public static IEndpointRouteBuilder MapUserEndpoints(this IEndpointRouteBuilder app)
    {
        // Solo un admin con sesión gestiona accesos; una API key nunca puede darse acceso a sí misma.
        var group = app.MapGroup("/api/users").WithTags("Usuarios").RequireAdmin();

        group.MapGet("", async (UserService service, CancellationToken ct) => Results.Ok(await service.ListAsync(ct)))
            .WithName("ListUsers")
            .WithSummary("Usuarios de la empresa.")
            .WithDescription("Exige sesión de un administrador. Incluye los desactivados y los que no han aceptado su invitación. No levanta eventos.")
            .Produces<IReadOnlyList<UserResponse>>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("", async (InviteUserRequest request, UserService service, CancellationToken ct) =>
            {
                var invitation = await service.InviteAsync(request, ct);
                return Results.Created("/api/users", invitation);
            })
            .WithName("InviteUser")
            .WithSummary("Da acceso a una persona y devuelve su invitación.")
            .WithDescription(
                "Exige sesión de un administrador. Crea el usuario con el rol indicado (member por defecto) y un token de un solo uso " +
                "que vence a las 72 horas. No se envía ningún correo: el administrador entrega el token a la persona, que lo usa en " +
                "POST /auth/accept-invitation. El token solo aparece en esta respuesta. Responde 409 si el email ya tiene usuario. No levanta eventos.")
            .Produces<InvitationResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPatch("/{id:long}", async (long id, UpdateUserRequest request, UserService service, CancellationToken ct) =>
                Results.Ok(await service.UpdateAsync(id, request, ct)))
            .WithName("UpdateUser")
            .WithSummary("Cambia el rol de un usuario o lo activa y desactiva.")
            .WithDescription(
                "Exige sesión de un administrador. Desactivar o cambiar el rol cierra las sesiones abiertas de ese usuario en su siguiente petición. " +
                "Responde 409 si el cambio dejaría a la empresa sin ningún administrador activo. No levanta eventos.")
            .Produces<UserResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{id:long}/invitation", async (long id, UserService service, CancellationToken ct) =>
                Results.Ok(await service.ReissueInvitationAsync(id, ct)))
            .WithName("ReissueInvitation")
            .WithSummary("Genera una invitación nueva para un usuario.")
            .WithDescription(
                "Exige sesión de un administrador. Sirve para reenviar una invitación vencida y también para restablecer una contraseña olvidada: " +
                "anula la contraseña actual, cierra las sesiones abiertas del usuario y devuelve un token nuevo de 72 horas. " +
                "Responde 400 si el usuario está desactivado. No levanta eventos.")
            .Produces<InvitationResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
