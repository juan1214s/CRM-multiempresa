using Crm.Application;

namespace Crm.Api;

public static class ApiKeyEndpoints
{
    public static IEndpointRouteBuilder MapApiKeyEndpoints(this IEndpointRouteBuilder app)
    {
        // Todo el grupo exige sesión de admin: una API key no puede crear ni revocar keys,
        // así una key filtrada no sirve para fabricarse otra y quedarse dentro.
        var group = app.MapGroup("/api/api-keys").WithTags("API keys").RequireAdmin();

        group.MapPost("", async (CreateApiKeyRequest request, ApiKeyService service, CancellationToken ct) =>
            {
                var created = await service.CreateAsync(request, ct);
                return Results.Created("/api/api-keys", created);
            })
            .WithName("CreateApiKey")
            .WithSummary("Crea una API key para una integración.")
            .WithDescription(
                "Exige sesión de un administrador. name dice para qué se usa; readOnly=true limita la key a consultas GET. " +
                "La key en claro solo aparece en esta respuesta: en la base queda su hash SHA-256 y un prefijo de 12 caracteres. No levanta eventos.")
            .Produces<CreatedApiKeyResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("", async (ApiKeyService service, CancellationToken ct) => Results.Ok(await service.ListAsync(ct)))
            .WithName("ListApiKeys")
            .WithSummary("API keys de la empresa, sin secretos.")
            .WithDescription(
                "Exige sesión de un administrador. Incluye las revocadas. Muestra el prefijo y el último uso, nunca la key ni su hash. No levanta eventos.")
            .Produces<IReadOnlyList<ApiKeyResponse>>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapDelete("/{id:long}", async (long id, ApiKeyService service, CancellationToken ct) =>
            {
                await service.RevokeAsync(id, ct);
                return Results.NoContent();
            })
            .WithName("RevokeApiKey")
            .WithSummary("Revoca una API key.")
            .WithDescription(
                "Exige sesión de un administrador. Desde la siguiente petición la key responde 401. No se borra, para conservar su historial. " +
                "Revocar dos veces responde 204. No levanta eventos.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
