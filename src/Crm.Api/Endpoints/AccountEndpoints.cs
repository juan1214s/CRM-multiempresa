using System.Security.Cryptography;
using System.Text;
using Crm.Application;
using Microsoft.AspNetCore.Mvc;

namespace Crm.Api;

public static class AccountEndpoints
{
    public const string AdminHeaderName = "X-Admin-Key";

    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/admin/accounts", CreateAccountAsync)
            .WithTags("Cuentas")
            .WithName("CreateAccount")
            .WithSummary("Da de alta una empresa, su API key y la invitación de su primer administrador.")
            .WithDescription(
                "Requiere el encabezado X-Admin-Key. Crea la empresa, su primera API key y su primer usuario (administrador) en un solo guardado. " +
                "La key y el token de invitación en claro solo aparecen en esta respuesta: en la base quedan sus hashes SHA-256. " +
                "El token se entrega a la persona de ownerEmail para que fije su contraseña en POST /auth/accept-invitation. " +
                "Responde 409 si ya existe un usuario con ese email y 503 si el servidor no tiene configurada una clave de administración. " +
                "Tiene el mismo límite por IP que el login (frena a quien prueba claves de administración): al superarlo responde 429 con Retry-After. No levanta eventos.")
            .RequireRateLimiting(RateLimitingExtensions.AnonymousIpPolicy)
            .Produces<CreateAccountResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        app.MapGet("/api/me", GetCurrentAccountAsync)
            .WithTags("Cuentas")
            .WithName("GetCurrentAccount")
            .WithSummary("Devuelve la empresa dueña de la API key.")
            .WithDescription(
                "Sirve para comprobar que una API key funciona y saber a qué empresa pertenece. " +
                "La empresa sale de la key, nunca de un parámetro. No levanta eventos.")
            .Produces<CurrentAccountResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return app;
    }

    private static async Task<IResult> CreateAccountAsync(
        CreateAccountRequest request,
        [FromHeader(Name = AdminHeaderName)] string? adminKey,
        IConfiguration configuration,
        AccountService accounts,
        HttpContext context,
        ILogger<AccountService> logger,
        CrmMetrics metrics,
        CancellationToken cancellationToken)
    {
        var configuredKey = configuration["Admin:Key"];
        if (string.IsNullOrEmpty(configuredKey))
        {
            ApiLog.AdminKeyNotConfigured(logger, ClientAddress.Text(context));
            return ApiProblem.Result(StatusCodes.Status503ServiceUnavailable, "El alta de empresas está desactivada: falta Admin:Key.");
        }

        // Esta clave da de alta empresas: cualquier intento fallido merece quedar registrado con su IP.
        if (!AdminKeyMatches(adminKey, configuredKey))
        {
            metrics.AuthRejected("admin_key");
            ApiLog.AdminKeyRejected(logger, context.Request.Path.Value ?? "/", ClientAddress.Text(context));
            return ApiProblem.Result(StatusCodes.Status401Unauthorized, "Clave de administración ausente o incorrecta.");
        }

        var created = await accounts.CreateAsync(request, cancellationToken);
        return Results.Created("/api/me", created);
    }

    private static async Task<IResult> GetCurrentAccountAsync(AccountService accounts, CancellationToken cancellationToken) =>
        Results.Ok(await accounts.GetCurrentAsync(cancellationToken));

    // Se comparan los hashes y no los textos para que FixedTimeEquals reciba siempre 32 bytes:
    // así ni el contenido ni la longitud de la clave se filtran por el tiempo de respuesta.
    private static bool AdminKeyMatches(string? provided, string expected) =>
        provided is not null &&
        CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(provided)),
            SHA256.HashData(Encoding.UTF8.GetBytes(expected)));
}
