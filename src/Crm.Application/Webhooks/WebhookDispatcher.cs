using System.Text.Json;
using Crm.Domain;
using Microsoft.Extensions.Logging;

namespace Crm.Application;

// Vive en Application y solo depende de puertos: así se prueba entero con repositorio,
// sender y reloj falsos, sin base de datos ni red.
public sealed class WebhookDispatcher(
    IWebhookDeliveryRepository deliveries,
    IWebhookSigner signer,
    IWebhookSender sender,
    IUnitOfWork unitOfWork,
    TimeProvider clock,
    CrmMetrics metrics,
    ILogger<WebhookDispatcher> logger)
{
    private static readonly JsonSerializerOptions BodyJsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<int> DispatchDueAsync(int batchSize, CancellationToken cancellationToken = default)
    {
        var due = await deliveries.GetDueAsync(clock.GetUtcNow(), batchSize, cancellationToken);

        foreach (var delivery in due)
        {
            var now = clock.GetUtcNow();
            var body = BuildBody(delivery.Event);
            var request = new WebhookRequest(
                delivery.Id, delivery.Subscription.Url, delivery.Event.Type, body,
                signer.HeaderName, signer.Sign(delivery.Subscription.Secret, body, now));

            try
            {
                var result = await sender.SendAsync(request, cancellationToken);
                if (result.Success)
                    delivery.MarkDelivered(result.StatusCode ?? 200, result.ResponseBody, now);
                else
                    delivery.MarkFailed(result.StatusCode, result.ResponseBody, now);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Un receptor caído o un timeout no deben tumbar el lote: cuenta como un intento fallido
                // y la entrega se reintenta más tarde. La cancelación sí se respeta (el proceso se detiene).
                // La excepción va al log: sin ella no se sabría por qué falla un receptor.
                AppLog.WebhookSenderError(logger, ex, delivery.Id, delivery.Event.Type, AppLog.HostOf(request.Url),
                    delivery.Attempt + 1, delivery.Subscription.AccountId);
                delivery.MarkFailed(null, ex.Message, now);
            }

            Record(delivery, request.Url);
        }

        if (due.Count > 0)
            await unitOfWork.SaveChangesAsync(cancellationToken);
        return due.Count;
    }

    // Un log y una métrica por intento. Nunca el cuerpo: lleva datos de clientes.
    private void Record(WebhookDelivery delivery, string url)
    {
        var host = AppLog.HostOf(url);
        var accountId = delivery.Subscription.AccountId;
        switch (delivery.Status)
        {
            case WebhookDeliveryStatus.Delivered:
                AppLog.WebhookDelivered(logger, delivery.Id, delivery.Event.Type, host, delivery.ResponseCode, delivery.Attempt, accountId);
                metrics.WebhookDelivery("delivered");
                break;
            case WebhookDeliveryStatus.Failed:
                AppLog.WebhookExhausted(logger, delivery.Id, delivery.Event.Type, host, delivery.ResponseCode, delivery.Attempt, accountId);
                metrics.WebhookDelivery("exhausted");
                break;
            default:
                AppLog.WebhookFailed(logger, delivery.Id, delivery.Event.Type, host, delivery.ResponseCode, delivery.Attempt,
                    delivery.NextRetryAt, accountId);
                metrics.WebhookDelivery("retrying");
                break;
        }
    }

    // El id es el del evento y no el de la entrega: si un receptor recibe el mismo aviso
    // dos veces (un reintento tras un timeout), puede reconocerlo y descartarlo.
    internal static string BuildBody(TimelineEvent e)
    {
        using var data = JsonDocument.Parse(e.Payload);
        return JsonSerializer.Serialize(new
        {
            id = e.Id,
            type = e.Type,
            accountId = e.AccountId,
            createdAt = e.CreatedAt,
            data = data.RootElement
        }, BodyJsonOptions);
    }
}
