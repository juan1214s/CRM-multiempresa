namespace Crm.Application;

// Caso de uso Reclamar: aparta las entregas que ya toca intentar y pasa sus ids a la cola.
// Lo llama el worker local cada pocos segundos, o una Lambda programada con EventBridge en AWS.
// No envía nada: de eso se encarga WebhookDeliverer, en este proceso o en otro.
public sealed class WebhookClaimer(IWebhookDeliveryRepository deliveries, IWebhookQueue queue, TimeProvider clock)
{
    // Devuelve cuántas entregas reclamó. La reserva (lease) debe durar más de lo que tarda en
    // entregarse un lote entero; si vence antes, otro proceso podría intentar la misma entrega.
    public async Task<int> ClaimAndEnqueueAsync(int batchSize, TimeSpan lease, CancellationToken cancellationToken = default)
    {
        var ids = await deliveries.ClaimDueAsync(clock.GetUtcNow(), batchSize, lease, cancellationToken);
        if (ids.Count > 0)
            await queue.EnqueueAsync(ids, cancellationToken);
        return ids.Count;
    }
}
