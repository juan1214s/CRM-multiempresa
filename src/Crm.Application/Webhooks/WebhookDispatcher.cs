using System.Text.Json;
using Crm.Domain;

namespace Crm.Application;

// Toma las entregas vencidas, arma el cuerpo, lo firma, lo envía y anota el resultado.
// Solo depende de puertos, así que se prueba entero con repositorio, sender y reloj falsos.
public sealed class WebhookDispatcher(
    IWebhookDeliveryRepository deliveries,
    IWebhookSigner signer,
    IWebhookSender sender,
    IUnitOfWork unitOfWork,
    TimeProvider clock)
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
                delivery.MarkFailed(null, ex.Message, now);
            }
        }

        if (due.Count > 0)
            await unitOfWork.SaveChangesAsync(cancellationToken);
        return due.Count;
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
