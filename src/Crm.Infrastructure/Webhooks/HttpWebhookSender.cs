using System.Globalization;
using System.Text;
using Crm.Application;
using Microsoft.Extensions.Options;

namespace Crm.Infrastructure;

// El envío real de un webhook: un POST HTTPS con el cuerpo firmado. El HttpClient llega de
// IHttpClientFactory con el handler de WebhookEgressPolicy (bloqueo de SSRF y sin redirecciones).
public sealed class HttpWebhookSender(HttpClient client, WebhookEgressPolicy policy, IOptions<WebhookOptions> options) : IWebhookSender
{
    // Lo que se lee de la respuesta del receptor. La entrega guarda 500 caracteres; leer más solo serviría para
    // que un receptor malicioso o roto nos hiciera descargar megas.
    public const int MaxResponseBytes = 4096;
    public const string UserAgent = "Crm-Webhooks/1.0";
    public const string IdHeader = "X-Webhook-Id";

    public async Task<WebhookSendResult> SendAsync(WebhookRequest request, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var uri))
            throw new WebhookDestinationBlockedException("(url inválida)", "la URL no es absoluta");
        policy.EnsureSchemeAllowed(uri);

        using var message = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(request.Body, Encoding.UTF8, "application/json")
        };
        message.Headers.TryAddWithoutValidation(request.SignatureHeaderName, request.Signature);
        message.Headers.Add(IdHeader, request.EventId.ToString(CultureInfo.InvariantCulture));
        message.Headers.UserAgent.ParseAdd(UserAgent);

        // El tiempo límite cubre todo, también leer el cuerpo: HttpClient.Timeout se detiene al llegar las
        // cabeceras, y un receptor que envía el cuerpo gota a gota retendría la entrega (y su conexión a la base).
        var timeout = TimeSpan.FromSeconds(Math.Max(options.Value.TimeoutSeconds, 1));
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        try
        {
            using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeoutSource.Token);
            var body = await ReadLimitedAsync(response.Content, timeoutSource.Token);
            // Solo 2xx es éxito. Un 3xx no se sigue y cuenta como fallo: el receptor debe dar su URL definitiva.
            return new WebhookSendResult(response.IsSuccessStatusCode, (int)response.StatusCode, body);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"El receptor no respondió en {timeout.TotalSeconds:0} s.");
        }
        catch (HttpRequestException ex) when (FindBlocked(ex) is { } blocked)
        {
            // El bloqueo se decide en el ConnectCallback y HttpClient lo envuelve: se entrega tal cual para que
            // quien entrega lo registre como evento de seguridad y no como un fallo de red cualquiera.
            throw blocked;
        }
    }

    private static async Task<string?> ReadLimitedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[MaxResponseBytes];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken);
            if (n == 0)
                break;
            read += n;
        }
        return read == 0 ? null : Encoding.UTF8.GetString(buffer, 0, read);
    }

    private static WebhookDestinationBlockedException? FindBlocked(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
            if (ex is WebhookDestinationBlockedException blocked)
                return blocked;
        return null;
    }
}
