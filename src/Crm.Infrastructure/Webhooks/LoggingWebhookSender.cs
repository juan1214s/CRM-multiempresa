using Crm.Application;
using Microsoft.Extensions.Logging;

namespace Crm.Infrastructure;

// Sender de relleno mientras no exista el HTTP real. Devuelve fallo a propósito: si devolviera
// éxito, las entregas quedarían como "delivered" sin que nadie las haya recibido nunca.
// Cuando se construya el sender HTTP: solo HTTPS, bloquear IPs privadas (SSRF),
// no seguir redirecciones y timeout corto.
public sealed class LoggingWebhookSender(ILogger<LoggingWebhookSender> logger) : IWebhookSender
{
    public const string NotSentMessage = "No enviado: LoggingWebhookSender no hace envíos reales.";

    public Task<WebhookSendResult> SendAsync(WebhookRequest request, CancellationToken cancellationToken = default)
    {
        // Ni el cuerpo (datos de clientes) ni la URL completa (puede llevar un token): solo el host.
        logger.LogInformation(
            "Webhook no enviado (sender de relleno): entrega {DeliveryId}, evento {EventType}, destino {TargetHost}, {Bytes} bytes",
            request.DeliveryId, request.EventType, Uri.TryCreate(request.Url, UriKind.Absolute, out var uri) ? uri.Host : "(url inválida)",
            request.Body.Length);
        return Task.FromResult(new WebhookSendResult(false, null, NotSentMessage));
    }
}
