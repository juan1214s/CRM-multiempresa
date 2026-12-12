namespace Crm.Api;

// Todos los logs de la capa Api en un solo lugar. Cada parámetro queda como campo propio en el JSON
// (State.AccountId, State.StatusCode...), que es lo que filtra CloudWatch Logs Insights.
// Los EventId son estables: las alarmas filtran por id, no por el texto del mensaje.
// Rangos: 1xxx peticiones, 2xxx seguridad, 3xxx auditoría, 4xxx webhooks (ver docs/observabilidad.md).
// Con [LoggerMessage] solo llegan al JSON los parámetros que aparecen en el mensaje: por eso cada uno está en el texto.
internal static partial class ApiLog
{
    public static readonly EventId RequestCompletedEvent = new(1000, "RequestCompleted");

    // El log por petición tiene demasiados campos para un mensaje legible, así que arma su estado a mano.
    public static void RequestCompleted(ILogger logger, LogLevel level, RequestLogState state) =>
        logger.Log(level, RequestCompletedEvent, state, null, static (s, _) => s.ToString());

    [LoggerMessage(EventId = 1001, EventName = "UnhandledException", Level = LogLevel.Error,
        Message = "Error no controlado en {Method} {Route} (cuenta {AccountId}, usuario {UserId}, traza {TraceId})")]
    public static partial void UnhandledException(
        ILogger logger, Exception exception, string method, string route, long? accountId, long? userId, string traceId);

    [LoggerMessage(EventId = 2000, EventName = "AuthRejected", Level = LogLevel.Warning,
        Message = "Petición rechazada en {Method} {Path}: {Reason} (ip {ClientIp})")]
    public static partial void AuthRejected(ILogger logger, string method, string path, string reason, string? clientIp);

    [LoggerMessage(EventId = 2001, EventName = "ReadOnlyKeyRejected", Level = LogLevel.Warning,
        Message = "La API key de solo lectura {ApiKeyId} intentó {Method} {Path} (cuenta {AccountId}, ip {ClientIp})")]
    public static partial void ReadOnlyKeyRejected(
        ILogger logger, long apiKeyId, string method, string path, long accountId, string? clientIp);

    [LoggerMessage(EventId = 2002, EventName = "AdminKeyRejected", Level = LogLevel.Warning,
        Message = "Clave de administración ausente o incorrecta en {Path} (ip {ClientIp})")]
    public static partial void AdminKeyRejected(ILogger logger, string path, string? clientIp);

    [LoggerMessage(EventId = 2003, EventName = "AdminKeyNotConfigured", Level = LogLevel.Warning,
        Message = "Se intentó dar de alta una empresa pero falta Admin:Key (ip {ClientIp})")]
    public static partial void AdminKeyNotConfigured(ILogger logger, string? clientIp);

    // Sin la key: solo su id (o el del usuario), que basta para saber a quién avisar o qué key revocar.
    [LoggerMessage(EventId = 2004, EventName = "RateLimited", Level = LogLevel.Warning,
        Message = "Límite {Limit} superado en {Method} {Path} (cuenta {AccountId}, key {ApiKeyId}, usuario {UserId}, ip {ClientIp})")]
    public static partial void RateLimited(
        ILogger logger, string limit, string method, string path, long? accountId, long? apiKeyId, long? userId, string? clientIp);
}
