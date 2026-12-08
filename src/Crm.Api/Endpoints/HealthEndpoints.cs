using Crm.Infrastructure;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Crm.Api;

// Dos preguntas distintas para quien vigila el servicio:
// - live: ¿el proceso responde? Si no, hay que reiniciarlo. No toca la base: si Postgres cae,
//   reiniciar la API no lo arregla y solo multiplicaría el problema.
// - ready: ¿puede atender peticiones? Revisa Postgres. Si falla, el balanceador deja de mandarle tráfico.
// Se exponen con MapGet y no con MapHealthChecks para que salgan en Swagger como el resto de rutas.
// No exigen API key y no revelan detalles internos: el motivo del fallo queda en el log.
public static class HealthEndpoints
{
    public const string ReadyTag = "ready";
    private static readonly TimeSpan DatabaseTimeout = TimeSpan.FromSeconds(3);

    public static IServiceCollection AddCrmHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks().AddDbContextCheck<CrmDbContext>("postgres", HealthStatus.Unhealthy, [ReadyTag]);

        // Sin límite, una base colgada dejaría al balanceador esperando hasta su propio timeout.
        services.Configure<HealthCheckServiceOptions>(o =>
        {
            foreach (var registration in o.Registrations)
                registration.Timeout = DatabaseTimeout;
        });
        return services;
    }

    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/health").WithTags("Sistema");

        // Se conserva tal cual: hay balanceadores y docker-compose que ya lo consultan.
        group.MapGet("", () => Results.Ok(new HealthResponse("ok")))
            .WithName("Health")
            .WithSummary("Estado del servicio (igual que /health/live).")
            .WithDescription("Responde 200 si el proceso está vivo. No exige API key para que un balanceador o Docker puedan consultarlo. No revisa la base: para eso está /health/ready.")
            .Produces<HealthResponse>();

        group.MapGet("/live", () => Results.Ok(new HealthResponse("ok")))
            .WithName("HealthLive")
            .WithSummary("Liveness: el proceso responde.")
            .WithDescription("Responde 200 mientras el proceso esté vivo. No revisa dependencias: si falla, la acción correcta es reiniciar el contenedor. No exige API key.")
            .Produces<HealthResponse>();

        group.MapGet("/ready", ReadyAsync)
            .WithName("HealthReady")
            .WithSummary("Readiness: el servicio puede atender peticiones.")
            .WithDescription(
                "Revisa que Postgres responda (con un límite de 3 segundos). Responde 200 si todo está bien y 503 si algo falla, " +
                "con el estado de cada dependencia pero sin detalles internos (el motivo queda en el log). " +
                "El balanceador lo usa para dejar de enviar tráfico a una instancia que no puede atenderlo. No exige API key.")
            .Produces<HealthResponse>()
            .Produces<HealthResponse>(StatusCodes.Status503ServiceUnavailable);

        return app;
    }

    private static async Task<IResult> ReadyAsync(HealthCheckService health, CancellationToken cancellationToken)
    {
        var report = await health.CheckHealthAsync(r => r.Tags.Contains(ReadyTag), cancellationToken);
        var checks = report.Entries.ToDictionary(e => e.Key, e => e.Value.Status == HealthStatus.Healthy ? "ok" : "unavailable");
        return report.Status == HealthStatus.Healthy
            ? Results.Ok(new HealthResponse("ok", checks))
            : Results.Json(new HealthResponse("unavailable", checks), statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}

/// <summary>Estado del servicio.</summary>
/// <param name="Status">ok o unavailable. Ejemplo: "ok".</param>
/// <param name="Checks">Estado de cada dependencia revisada (solo en /health/ready). Ejemplo: { "postgres": "ok" }.</param>
public sealed record HealthResponse(string Status, IReadOnlyDictionary<string, string>? Checks = null);
