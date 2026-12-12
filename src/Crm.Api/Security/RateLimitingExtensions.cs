using System.Globalization;
using System.Threading.RateLimiting;
using Crm.Application;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Crm.Api;

// Límite de peticiones en dos partes:
// - Global, por credencial: cada API key y cada usuario con sesión tiene su contador en /api. Así una
//   integración en bucle o una key filtrada frena solo a quien la usa y no a las demás empresas.
// - Política "anonymous-ip", por IP: en las rutas sin credencial (login, aceptar invitación, alta de empresas).
//   Complementa el bloqueo por email del login (LoginThrottle): ese frena muchas contraseñas contra un email;
//   este, una contraseña contra muchos emails desde la misma IP.
// Los contadores viven en la memoria de cada instancia (ver docs/decisiones.md). Las inundaciones masivas
// se frenan antes, en el WAF.
public static class RateLimitingExtensions
{
    public const string AnonymousIpPolicy = "anonymous-ip";

    // Valores de la etiqueta de la métrica y del campo Limit del log: un conjunto pequeño y fijo.
    private const string ApiKeyLimit = "apikey";
    private const string SessionLimit = "session";
    private const string AnonymousIpLimit = "anonymous_ip";

    // Guarda en la petición qué límite la rechazó, para que OnRejected lo registre sin adivinarlo.
    private static readonly object RejectedLimitKey = new();

    public static IServiceCollection AddCrmRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<RateLimitingOptions>(configuration.GetSection(RateLimitingOptions.SectionName));

        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ByCredential);
            o.AddPolicy(AnonymousIpPolicy, ByIp);
            o.OnRejected = OnRejectedAsync;
        });
        return services;
    }

    // La cuenta la deja ApiKeyMiddleware, que corre antes: por eso UseRateLimiter va después de él.
    // Sin credencial (health, /auth, /admin, o una petición que ApiKeyMiddleware ya rechazó) no hay límite global.
    // El límite se incluye en la clave de la partición: si cambia la configuración, el contador nuevo lo usa.
    private static RateLimitPartition<string> ByCredential(HttpContext context)
    {
        var current = context.RequestServices.GetRequiredService<CurrentAccount>();
        var options = Options(context);

        if (current.ApiKeyId is { } apiKeyId)
            return Window($"{ApiKeyLimit}:{apiKeyId}", options.ApiKey, context, ApiKeyLimit);

        if (current.UserId is { } userId)
            return Window($"{SessionLimit}:{userId}", options.Session, context, SessionLimit);

        return RateLimitPartition.GetNoLimiter(string.Empty);
    }

    // Sin IP conocida (no debería pasar detrás del balanceador) todas comparten el contador "unknown":
    // es preferible limitar de más a dejar la ruta sin límite.
    private static RateLimitPartition<string> ByIp(HttpContext context) =>
        Window($"{AnonymousIpLimit}:{ClientAddress.Text(context) ?? "unknown"}", Options(context).AnonymousIp, context, AnonymousIpLimit);

    private static RateLimitPartition<string> Window(string key, RateLimitRule rule, HttpContext context, string limit)
    {
        context.Items[RejectedLimitKey] = limit;
        return RateLimitPartition.GetFixedWindowLimiter($"{key}:{rule.PermitLimit}/{rule.WindowSeconds}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = rule.PermitLimit,
            Window = TimeSpan.FromSeconds(rule.WindowSeconds),
            // Sin cola: quien se pasa recibe 429 enseguida, en vez de quedarse esperando con la conexión abierta.
            QueueLimit = 0,
            AutoReplenishment = true
        });
    }

    private static RateLimitingOptions Options(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptionsMonitor<RateLimitingOptions>>().CurrentValue;

    // Mismo formato de error que el resto de la API y el mismo Retry-After que el bloqueo del login.
    // El log no lleva la key, solo su id: con él se sabe a quién avisar o qué key revocar.
    private static async ValueTask OnRejectedAsync(OnRejectedContext rejected, CancellationToken cancellationToken)
    {
        var context = rejected.HttpContext;
        var limit = context.Items[RejectedLimitKey] as string ?? AnonymousIpLimit;
        var current = context.RequestServices.GetRequiredService<CurrentAccount>();

        if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);

        context.RequestServices.GetRequiredService<CrmMetrics>().RateLimited(limit);
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RateLimitingExtensions).FullName!);
        ApiLog.RateLimited(logger, limit, context.Request.Method, context.Request.Path.Value ?? "/",
            current.IsAuthenticated ? current.AccountId : null, current.ApiKeyId, current.UserId, ClientAddress.Text(context));

        await ApiProblem.WriteAsync(context, StatusCodes.Status429TooManyRequests,
            "Demasiadas peticiones: espera los segundos que indica Retry-After antes de reintentar.", cancellationToken);
    }
}
