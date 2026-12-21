using System.Globalization;
using Amazon.SQS;
using Amazon.SQS.Model;
using Crm.Application;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Crm.Infrastructure;

// Implementación de IWebhookQueue con AWS SQS (usada en eco, staging y prod).
// Publica solo el id de la entrega en cada mensaje ("42"): sin datos personales en la cola,
// y con lotes de hasta 10 mensajes (el máximo que acepta SendMessageBatchAsync).
public sealed class SqsWebhookQueue(
    IAmazonSQS sqs,
    IOptions<WebhookOptions> options,
    ILogger<SqsWebhookQueue> logger) : IWebhookQueue
{
    internal const int MaxBatchSize = 10;

    public async Task EnqueueAsync(IReadOnlyList<long> deliveryIds, CancellationToken cancellationToken = default)
    {
        if (deliveryIds.Count == 0)
            return;

        var queueUrl = options.Value.SqsQueueUrl?.Trim();
        if (string.IsNullOrWhiteSpace(queueUrl))
            throw new InvalidOperationException("Falta Webhooks:SqsQueueUrl en la configuración.");

        foreach (var batch in deliveryIds.Chunk(MaxBatchSize))
        {
            var entries = batch.Select(id =>
            {
                var text = id.ToString(CultureInfo.InvariantCulture);
                return new SendMessageBatchRequestEntry { Id = text, MessageBody = text };
            }).ToList();

            var response = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest
            {
                QueueUrl = queueUrl,
                Entries = entries
            }, cancellationToken);

            // Un fallo parcial no detiene los demás lotes: las entregas que no entraron a SQS
            // conservan su reserva (locked_until) y se volverán a reclamar al vencer.
            if (response.Failed is { Count: > 0 })
            {
                foreach (var failed in response.Failed)
                    logger.LogError(
                        "SQS rechazó el webhook {DeliveryId}: {Code} - {Message}",
                        failed.Id, failed.Code, failed.Message);
            }
        }
    }
}
