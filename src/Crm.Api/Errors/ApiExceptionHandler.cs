using Crm.Application;
using Crm.Domain;
using Microsoft.AspNetCore.Diagnostics;

namespace Crm.Api;

public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var (status, title) = exception switch
        {
            DomainException e => (StatusCodes.Status400BadRequest, e.Message),
            BadHttpRequestException => (StatusCodes.Status400BadRequest, "La petición no es válida: revisa el JSON y los tipos de cada campo."),
            NotFoundException e => (StatusCodes.Status404NotFound, e.Message),
            ConflictException e => (StatusCodes.Status409Conflict, e.Message),
            // El detalle de un error inesperado va al log y nunca al cliente: puede revelar SQL o rutas internas.
            _ => (StatusCodes.Status500InternalServerError, "Ocurrió un error inesperado.")
        };

        if (status == StatusCodes.Status500InternalServerError)
            logger.LogError(exception, "Error no controlado en {Method} {Path}", context.Request.Method, context.Request.Path);

        await ApiProblem.WriteAsync(context, status, title, cancellationToken);
        return true;
    }
}
