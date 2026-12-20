using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Crm.Api;

// Rechaza peticiones que llegan directo a API Gateway saltándose CloudFront.
// En local (OriginVerify:Secret vacío) no hace nada y deja pasar todo.
public sealed class OriginVerifyMiddleware(RequestDelegate next, IOptions<OriginVerifyOptions> options)
{
    public const string HeaderName = "X-Origin-Verify";

    public Task InvokeAsync(HttpContext context)
    {
        var expected = options.Value.Secret;
        if (string.IsNullOrWhiteSpace(expected))
            return next(context);

        var values = context.Request.Headers[HeaderName];
        if (values.Count == 1 && Matches(expected, values[0]!))
            return next(context);

        return ApiProblem.WriteAsync(
            context,
            StatusCodes.Status403Forbidden,
            "Origen no autorizado.",
            context.RequestAborted);
    }

    private static bool Matches(string expected, string actual) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected),
            Encoding.UTF8.GetBytes(actual));
}
