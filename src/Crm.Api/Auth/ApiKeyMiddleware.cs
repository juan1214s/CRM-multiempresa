using System.Diagnostics;
using Crm.Application;

namespace Crm.Api;

// Único punto que decide de qué empresa es cada petición a /api. Acepta dos credenciales:
// la API key (integraciones) o la cookie de sesión (personas en el dashboard).
// Si llegan las dos, manda la API key: es la que eligió explícitamente quien hizo la petición.
// Cada rechazo deja un Warning con el motivo y la IP (nunca la key): en volumen es alguien probando credenciales.
public sealed class ApiKeyMiddleware(RequestDelegate next, CrmMetrics metrics, ILogger<ApiKeyMiddleware> logger)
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

        var clientIp = ClientAddress.Of(context);
        var apiKeyHeader = context.Request.Headers[HeaderName];
        if (!string.IsNullOrWhiteSpace(apiKeyHeader))
        {
            var apiKey = await authenticator.AuthenticateAsync(apiKeyHeader, clientIp, context.RequestAborted);
            if (apiKey is null)
            {
                await RejectAsync(context, StatusCodes.Status401Unauthorized, "invalid_api_key",
                    "API key ausente, desconocida o revocada.");
                return;
            }

            // Se aplica aquí y no en cada endpoint: una ruta nueva queda protegida sin que nadie se acuerde.
            if (apiKey.ReadOnly && !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
            {
                metrics.AuthRejected("read_only_key");
                ApiLog.ReadOnlyKeyRejected(logger, apiKey.Id, context.Request.Method, context.Request.Path.Value ?? "/",
                    apiKey.AccountId, clientIp?.ToString());
                await ApiProblem.WriteAsync(context, StatusCodes.Status403Forbidden,
                    "Esta API key es de solo lectura: solo permite consultas GET.", context.RequestAborted);
                return;
            }

            currentAccount.Set(apiKey);
            await NextWithScopeAsync(context, currentAccount);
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
                await RejectAsync(context, StatusCodes.Status401Unauthorized, "invalid_session",
                    "La sesión ya no es válida: inicia sesión de nuevo.");
                return;
            }

            currentAccount.Set(session);
            await NextWithScopeAsync(context, currentAccount);
            return;
        }

        await RejectAsync(context, StatusCodes.Status401Unauthorized, "missing_credentials",
            "Falta la API key (X-Api-Key) o la sesión.");
    }

    // El scope pone la cuenta y el usuario en todo log que se escriba durante la petición
    // (un warning de EF, un error de un servicio), aunque ese log no los conozca.
    // Las etiquetas hacen lo mismo con la traza de OpenTelemetry: permiten buscar "las peticiones lentas
    // de la cuenta 42". En trazas sí se puede (cada una se guarda aparte); en métricas no, por el costo.
    private async Task NextWithScopeAsync(HttpContext context, CurrentAccount current)
    {
        Activity.Current?.SetTag("crm.account_id", current.AccountId);
        Activity.Current?.SetTag("crm.auth_kind", current.AuthKind);

        using (logger.BeginScope(new Dictionary<string, object?>
        {
            ["AccountId"] = current.AccountId,
            ["UserId"] = current.UserId,
            ["ApiKeyId"] = current.ApiKeyId
        }))
        {
            await next(context);
        }
    }

    private Task RejectAsync(HttpContext context, int status, string reason, string title)
    {
        metrics.AuthRejected(reason);
        ApiLog.AuthRejected(logger, context.Request.Method, context.Request.Path.Value ?? "/", reason, ClientAddress.Text(context));
        return ApiProblem.WriteAsync(context, status, title, context.RequestAborted);
    }
}
