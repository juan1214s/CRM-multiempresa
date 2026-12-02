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
        // Sin el cuerpo: lleva datos de clientes y no debe terminar en los logs.
        logger.LogInformation(
            "Webhook no enviado (sender de relleno): entrega {DeliveryId}, evento {EventType}, destino {Url}, {Bytes} bytes",
            request.DeliveryId, request.EventType, request.Url, request.Body.Length);
        return Task.FromResult(new WebhookSendResult(false, null, NotSentMessage));
    }
}
