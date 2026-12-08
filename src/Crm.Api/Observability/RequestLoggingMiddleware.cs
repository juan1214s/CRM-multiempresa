using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;

namespace Crm.Api;

// Un log por petición, con la empresa, quién llamó, la ruta, el código y lo que tardó.
// Va por fuera de UseExceptionHandler para ver también los 500 con su código final.
// Nunca registra cuerpos, query string, encabezados de credenciales ni cookies.
public sealed class RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger)
{
    private const int UserAgentMaxLength = 200;

    public async Task InvokeAsync(HttpContext context)
    {
        // Un balanceador consulta /health cada pocos segundos: registrarlo solo sería ruido y costo.
        if (context.Request.Path.StartsWithSegments("/health"))
        {
            await next(context);
            return;
        }

        var traceId = RequestTrace.Id(context);
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[RequestTrace.HeaderName] = traceId;
            return Task.CompletedTask;
        });

        var started = Stopwatch.GetTimestamp();
        var failed = false;
        try
        {
            await next(context);
        }
        catch
        {
            // Solo llega aquí si el manejador de excepciones no pudo responder (la respuesta ya había empezado).
            failed = true;
            throw;
        }
        finally
        {
            Log(context, traceId, Stopwatch.GetElapsedTime(started).TotalMilliseconds, failed);
        }
    }

    private void Log(HttpContext context, string traceId, double elapsedMs, bool failed)
    {
        var status = failed ? StatusCodes.Status500InternalServerError : context.Response.StatusCode;
        var level = LevelFor(status);
        if (!logger.IsEnabled(level))
            return;

        // Scoped: es la misma instancia que llenó ApiKeyMiddleware en esta petición.
        var current = context.RequestServices.GetService<CurrentAccount>();
        var userAgent = context.Request.Headers.UserAgent.ToString();
        if (userAgent.Length > UserAgentMaxLength)
            userAgent = userAgent[..UserAgentMaxLength];

        ApiLog.RequestCompleted(logger, level, new RequestLogState(
            context.Request.Method, RouteOf(context), context.Request.Path.Value ?? "/", status,
            Math.Round(elapsedMs, 1),
            current is { IsAuthenticated: true } ? current.AccountId : null,
            current?.UserId, current?.ApiKeyId, current?.AuthKind,
            ClientAddress.Text(context), userAgent.Length == 0 ? null : userAgent, traceId));
    }

    // La plantilla (/api/customers/{id}) y no la ruta real: agrupa todas las peticiones de un endpoint
    // en la misma serie. UseExceptionHandler borra el endpoint antes de reejecutar, por eso en un 500
    // se recupera de IExceptionHandlerFeature.
    private static string RouteOf(HttpContext context)
    {
        var endpoint = context.GetEndpoint() ?? context.Features.Get<IExceptionHandlerFeature>()?.Endpoint;
        return (endpoint as RouteEndpoint)?.RoutePattern.RawText is { } pattern
            ? (pattern.StartsWith('/') ? pattern : "/" + pattern)
            : "(sin ruta)";
    }

    // 401, 403 y 429 son Warning: en volumen indican alguien probando credenciales o una integración rota.
    // El resto de 4xx es un error del cliente que no requiere atención.
    internal static LogLevel LevelFor(int status) => status switch
    {
        >= 500 => LogLevel.Error,
        StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden or StatusCodes.Status429TooManyRequests => LogLevel.Warning,
        _ => LogLevel.Information
    };
}
