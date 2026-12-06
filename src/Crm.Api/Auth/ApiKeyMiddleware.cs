using Crm.Application;

namespace Crm.Api;

// Único punto que decide de qué empresa es cada petición a /api. Acepta dos credenciales:
// la API key (integraciones) o la cookie de sesión (personas en el dashboard).
// Si llegan las dos, manda la API key: es la que eligió explícitamente quien hizo la petición.
public sealed class ApiKeyMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Api-Key";
    private static readonly PathString ProtectedPrefix = "/api";

    // Los servicios con vida por petición se piden en InvokeAsync y no en el constructor,
    // porque el middleware se crea una sola vez para toda la aplicación.
    public async Task InvokeAsync(
        HttpContext context, ApiKeyAuthenticator authenticator, AuthService auth, CurrentAccount currentAccount)
    {
        if (!context.Request.Path.StartsWithSegments(ProtectedPrefix))
        {
            await next(context);
            return;
        }

        var apiKeyHeader = context.Request.Headers[HeaderName];
        if (!string.IsNullOrWhiteSpace(apiKeyHeader))
        {
            var apiKey = await authenticator.AuthenticateAsync(apiKeyHeader, context.RequestAborted);
            if (apiKey is null)
            {
                await ApiProblem.WriteAsync(context, StatusCodes.Status401Unauthorized,
                    "API key ausente, desconocida o revocada.", context.RequestAborted);
                return;
            }

            // Se aplica aquí y no en cada endpoint: una ruta nueva queda protegida sin que nadie se acuerde.
            if (apiKey.ReadOnly && !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
            {
                await ApiProblem.WriteAsync(context, StatusCodes.Status403Forbidden,
                    "Esta API key es de solo lectura: solo permite consultas GET.", context.RequestAborted);
                return;
            }

            currentAccount.Set(apiKey.AccountId);
            await next(context);
            return;
        }

        if (SessionCookie.TryRead(context.User, out var userId, out var accountId, out var version))
        {
            var session = await auth.ValidateSessionAsync(userId, accountId, version, context.RequestAborted);
            if (session is null)
            {
                // Usuario desactivado, rol o contraseña cambiados: se borra la cookie para que
                // el dashboard vuelva al login en lugar de reintentar con una sesión muerta.
                await SessionCookie.SignOutAsync(context);
                await ApiProblem.WriteAsync(context, StatusCodes.Status401Unauthorized,
                    "La sesión ya no es válida: inicia sesión de nuevo.", context.RequestAborted);
                return;
            }

            currentAccount.Set(session);
            await next(context);
            return;
        }

        await ApiProblem.WriteAsync(context, StatusCodes.Status401Unauthorized,
            "Falta la API key (X-Api-Key) o la sesión.", context.RequestAborted);
    }
}
