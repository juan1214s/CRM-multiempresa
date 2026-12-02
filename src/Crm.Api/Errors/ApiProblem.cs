using Microsoft.AspNetCore.Mvc;

namespace Crm.Api;

// Un solo formato de error para toda la API: el middleware, el manejador de excepciones
// y los endpoints responden { title, status }, así el cliente lo lee siempre igual.
public static class ApiProblem
{
    private const string ContentType = "application/problem+json";

    public static IResult Result(int status, string title) =>
        Results.Json(Body(status, title), contentType: ContentType, statusCode: status);

    public static Task WriteAsync(HttpContext context, int status, string title, CancellationToken cancellationToken)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(Body(status, title), options: null, ContentType, cancellationToken);
    }

    private static ProblemDetails Body(int status, string title) => new() { Title = title, Status = status };
}
