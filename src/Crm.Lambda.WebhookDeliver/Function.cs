using Amazon.Lambda.Core;
using Amazon.Lambda.Serialization.SystemTextJson;
using Amazon.Lambda.SQSEvents;
using Crm.Application;
using Crm.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

[assembly: LambdaSerializer(typeof(DefaultLambdaJsonSerializer))]

namespace Crm.Lambda.WebhookDeliver;

// Lambda disparada por SQS (event source mapping con ReportBatchItemFailures).
// Recibe los ids de entrega, los entrega uno por uno y solo reporta a SQS los mensajes que fallaron.
public sealed class Function(IServiceProvider services)
{
    public Function() : this(WorkerHost.BuildServiceProvider()) { }

    public async Task<SQSBatchResponse> FunctionHandler(SQSEvent sqsEvent, ILambdaContext? context = null)
    {
        var logger = services.GetRequiredService<ILogger<Function>>();
        var failures = new List<SQSBatchResponse.BatchItemFailure>();

        foreach (var record in sqsEvent.Records ?? [])
        {
            if (!long.TryParse(record.Body?.Trim(), out var deliveryId) || deliveryId <= 0)
            {
                logger.LogError("Mensaje SQS {MessageId} con deliveryId inválido", record.MessageId);
                failures.Add(new SQSBatchResponse.BatchItemFailure { ItemIdentifier = record.MessageId });
                continue;
            }

            try
            {
                await using var scope = services.CreateAsyncScope();
                var deliverer = scope.ServiceProvider.GetRequiredService<WebhookDeliverer>();
                await deliverer.DeliverAsync(deliveryId);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Falló la entrega del webhook {DeliveryId} (SQS {MessageId})", deliveryId, record.MessageId);
                failures.Add(new SQSBatchResponse.BatchItemFailure { ItemIdentifier = record.MessageId });
            }
        }

        return new SQSBatchResponse(failures);
    }
}
