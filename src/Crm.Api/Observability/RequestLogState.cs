using System.Collections;
using System.Globalization;

namespace Crm.Api;

// Los campos del log por petición. Al ser una lista de pares, el formateador JSON escribe cada uno
// como State.<Nombre> y OpenTelemetry los exporta como atributos, igual que con [LoggerMessage].
public sealed record RequestLogState(
    string Method,
    string Route,
    string Path,
    int StatusCode,
    double ElapsedMs,
    long? AccountId,
    long? UserId,
    long? ApiKeyId,
    string? AuthKind,
    string? ClientIp,
    string? UserAgent,
    string TraceId) : IReadOnlyList<KeyValuePair<string, object?>>
{
    private const string Template =
        "{Method} {Route} respondió {StatusCode} en {ElapsedMs} ms (cuenta {AccountId}, {AuthKind}, ip {ClientIp}, traza {TraceId})";

    private KeyValuePair<string, object?>[] Fields => field ??=
    [
        new(nameof(Method), Method),
        new(nameof(Route), Route),
        new(nameof(Path), Path),
        new(nameof(StatusCode), StatusCode),
        new(nameof(ElapsedMs), ElapsedMs),
        new(nameof(AccountId), AccountId),
        new(nameof(UserId), UserId),
        new(nameof(ApiKeyId), ApiKeyId),
        new(nameof(AuthKind), AuthKind),
        new(nameof(ClientIp), ClientIp),
        new(nameof(UserAgent), UserAgent),
        new(nameof(TraceId), TraceId),
        // La plantilla original: los proveedores la usan para agrupar mensajes iguales.
        new("{OriginalFormat}", Template)
    ];

    public int Count => Fields.Length;

    public KeyValuePair<string, object?> this[int index] => Fields[index];

    public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => ((IEnumerable<KeyValuePair<string, object?>>)Fields).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // Los vacíos se escriben "-" para que el mensaje se lea igual con o sin autenticación.
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{Method} {Route} respondió {StatusCode} en {ElapsedMs} ms (cuenta {AccountId?.ToString(CultureInfo.InvariantCulture) ?? "-"}, {AuthKind ?? "-"}, ip {ClientIp ?? "-"}, traza {TraceId})");
}
