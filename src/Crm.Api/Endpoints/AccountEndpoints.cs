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
            .WithSummary("Da de alta una empresa y genera su API key.")
            .WithDescription(
                "Requiere el encabezado X-Admin-Key. Crea la empresa y su primera API key en un solo guardado. " +
                "La key en claro solo aparece en esta respuesta: en la base queda su hash SHA-256 y un prefijo de 12 caracteres. " +
                "Responde 503 si el servidor no tiene configurada una clave de administración. No levanta eventos.")
            .Produces<CreateAccountResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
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
        CancellationToken cancellationToken)
    {
        var configuredKey = configuration["Admin:Key"];
        if (string.IsNullOrEmpty(configuredKey))
            return ApiProblem.Result(StatusCodes.Status503ServiceUnavailable, "El alta de empresas está desactivada: falta Admin:Key.");

        if (!AdminKeyMatches(adminKey, configuredKey))
            return ApiProblem.Result(StatusCodes.Status401Unauthorized, "Clave de administración ausente o incorrecta.");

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
