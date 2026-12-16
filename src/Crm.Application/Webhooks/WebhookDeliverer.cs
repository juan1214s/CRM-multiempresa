using System.Text.Json;
using Crm.Domain;
using Microsoft.Extensions.Logging;

namespace Crm.Application;

// Caso de uso Entregar: un intento de una entrega, por id. No sabe de dónde viene el id (la cola en
// memoria, SQS o una prueba): por eso el mismo código sirve al worker local, a la Lambda de la versión
// económica y a la Lambda Entregar de producción. Solo depende de puertos: se prueba con dobles falsos.
public sealed class WebhookDeliverer(
    IWebhookDeliveryRepository deliveries,
    IWebhookSigner signer,
    IWebhookSender sender,
    IUnitOfWork unitOfWork,
    TimeProvider clock,
    CrmMetrics metrics,
    ILogger<WebhookDeliverer> logger)
{
    private static readonly JsonSerializerOptions BodyJsonOptions = new(JsonSerializerDefaults.Web);

    // true si se hizo un intento (con éxito o no); false si se descartó sin enviar.
    public async Task<bool> DeliverAsync(long deliveryId, CancellationToken cancellationToken = default)
    {
        var delivery = await deliveries.GetForDeliveryAsync(deliveryId, cancellationToken);
        if (delivery is null)
        {
            AppLog.WebhookDeliverySkipped(logger, deliveryId, "no existe");
            return false;
        }

        var now = clock.GetUtcNow();
        // Un aviso repetido llega con la entrega ya resuelta o con el siguiente intento en el futuro.
        // Enviarla otra vez sería avisar dos veces y gastar un intento que no le toca.
        if (!delivery.IsDue(now))
        {
            AppLog.WebhookDeliverySkipped(logger, deliveryId, "ya no toca intentarla");
            return false;
        }
        if (!delivery.Subscription.Active)
        {
            AppLog.WebhookDeliverySkipped(logger, deliveryId, "la suscripción está desactivada");
            return false;
        }

        var body = BuildBody(delivery.Event);
        var request = new WebhookRequest(
            delivery.Id, delivery.EventId, delivery.Subscription.Url, delivery.Event.Type, body,
            signer.HeaderName, signer.Sign(delivery.Subscription.Secret, body, now));

        try
        {
            var result = await sender.SendAsync(request, cancellationToken);
            if (result.Success)
                delivery.MarkDelivered(result.StatusCode ?? 200, result.ResponseBody, now);
            else
                delivery.MarkFailed(result.StatusCode, result.ResponseBody, now);
        }
        catch (WebhookDestinationBlockedException ex)
        {
            // Cuenta como un intento fallido más: se reintenta como cualquier fallo y, si nunca deja de
            // apuntar a la red interna, termina en failed. El log de seguridad avisa desde el primer intento.
            AppLog.WebhookDestinationBlocked(logger, delivery.Id, ex.Host, ex.Reason, delivery.Event.Type,
                delivery.Attempt + 1, delivery.Subscription.AccountId);
            delivery.MarkFailed(null, ex.Message, now);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Un receptor caído o un timeout cuentan como intento fallido y se reintentan más tarde.
            // La cancelación del proceso sí se respeta: la reserva vence y otro retoma la entrega.
            // La excepción va al log: sin ella no se sabría por qué falla un receptor.
            AppLog.WebhookSenderError(logger, ex, delivery.Id, delivery.Event.Type, AppLog.HostOf(request.Url),
                delivery.Attempt + 1, delivery.Subscription.AccountId);
            delivery.MarkFailed(null, ex.Message, now);
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConflictException)
        {
            // Otro proceso guardó un resultado para esta misma entrega mientras se enviaba (token de
            // concurrencia). El suyo se queda; el receptor recibió el aviso dos veces y lo reconoce por el id.
            AppLog.WebhookDeliverySkipped(logger, deliveryId, "otro proceso guardó su resultado al mismo tiempo");
            return true;
        }

        Record(delivery, request.Url);
        return true;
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
