using System.Diagnostics;

namespace Crm.Api;

// El mismo id que llevan los logs, las trazas de OpenTelemetry y las respuestas de error:
// quien reporta un fallo da este id y se encuentra la petición exacta en CloudWatch.
public static class RequestTrace
{
    public const string HeaderName = "X-Trace-Id";

    // ASP.NET Core abre una Activity por petición mientras haya logging activo, así que casi
    // siempre existe; TraceIdentifier es el respaldo por si un día se apaga.
    public static string Id(HttpContext context) =>
        Activity.Current is { } activity ? activity.TraceId.ToHexString() : context.TraceIdentifier;
}
