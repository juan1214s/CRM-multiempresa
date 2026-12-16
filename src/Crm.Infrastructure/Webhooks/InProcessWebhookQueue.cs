using Crm.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Crm.Infrastructure;

// La cola en memoria: entrega los ids reclamados en este mismo proceso. La usan el worker local y la
// versión económica (una Lambda que reclama y entrega). En producción la reemplaza una cola externa (SQS).
//
// Cada entrega va en su propio scope, como si fuera un mensaje aparte: su propio DbContext, así que un
// fallo o un conflicto en una no deja estado a medias en las demás. Y van varias a la vez, porque casi todo
// el tiempo de un envío es esperar al receptor: con una sola, un receptor lento frenaría a todos.
public sealed class InProcessWebhookQueue(
    IServiceScopeFactory scopeFactory,
    IOptions<WebhookOptions> options,
    ILogger<InProcessWebhookQueue> logger) : IWebhookQueue
{
    public Task EnqueueAsync(IReadOnlyList<long> deliveryIds, CancellationToken cancellationToken = default)
    {
        var parallel = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(options.Value.MaxParallelDeliveries, 1),
            CancellationToken = cancellationToken
        };

        return Parallel.ForEachAsync(deliveryIds, parallel, async (deliveryId, ct) =>
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<WebhookDeliverer>().DeliverAsync(deliveryId, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Por ejemplo, la base no respondió al guardar. La entrega conserva su reserva hasta que vence,
                // y entonces se vuelve a reclamar. Las demás del lote siguen.
                logger.LogError(ex, "Falló la entrega del webhook {DeliveryId}", deliveryId);
            }
        });
    }
}
