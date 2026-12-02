using Crm.Application;

namespace Crm.Api;

public sealed class ApiKeyMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Api-Key";
    private static readonly PathString ProtectedPrefix = "/api";

    // Los servicios con vida por petición se piden en InvokeAsync y no en el constructor,
    // porque el middleware se crea una sola vez para toda la aplicación.
    public async Task InvokeAsync(HttpContext context, ApiKeyAuthenticator authenticator, CurrentAccount currentAccount)
    {
        if (!context.Request.Path.StartsWithSegments(ProtectedPrefix))
        {
            await next(context);
            return;
        }

        var accountId = await authenticator.AuthenticateAsync(context.Request.Headers[HeaderName], context.RequestAborted);
        if (accountId is null)
        {
            await ApiProblem.WriteAsync(context, StatusCodes.Status401Unauthorized,
                "API key ausente, desconocida o revocada.", context.RequestAborted);
            return;
        }

        currentAccount.Set(accountId.Value);
        await next(context);
    }
}
