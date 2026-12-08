using Microsoft.AspNetCore.Mvc;

namespace Crm.Api;

// Un solo formato de error para toda la API: el middleware, el manejador de excepciones
// y los endpoints responden { title, status, traceId }, así el cliente lo lee siempre igual.
// traceId es el mismo id de los logs: con él se encuentra la petición exacta en CloudWatch.
public static class ApiProblem
{
    private const string ContentType = "application/problem+json";

    // Un IResult propio y no Results.Json: el traceId sale del HttpContext, que solo existe al ejecutarse.
    public static IResult Result(int status, string title) => new ProblemResult(status, title);

    public static Task WriteAsync(HttpContext context, int status, string title, CancellationToken cancellationToken)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(Body(context, status, title), options: null, ContentType, cancellationToken);
    }

    private static ProblemDetails Body(HttpContext context, int status, string title) => new()
    {
        Title = title,
        Status = status,
        Extensions = { ["traceId"] = RequestTrace.Id(context) }
    };

    private sealed class ProblemResult(int status, string title) : IResult, IStatusCodeHttpResult
    {
        public int? StatusCode => status;

        public Task ExecuteAsync(HttpContext httpContext) =>
            WriteAsync(httpContext, status, title, httpContext.RequestAborted);
    }
}
