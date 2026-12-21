using Amazon.Lambda.Core;
using Amazon.Lambda.Serialization.SystemTextJson;
using Crm.Application;
using Crm.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

[assembly: LambdaSerializer(typeof(DefaultLambdaJsonSerializer))]

namespace Crm.Lambda.WebhookClaim;

// Lambda disparada por EventBridge Scheduler cada minuto.
// Reclama entregas vencidas y pasa sus ids a IWebhookQueue (en memoria en local/pruebas; SQS en AWS).
public sealed class Function(IServiceProvider services)
{
    public Function() : this(WorkerHost.BuildServiceProvider()) { }

    public async Task<int> FunctionHandler(ILambdaContext? context = null)
    {
        var settings = services.GetRequiredService<IOptions<WebhookOptions>>().Value;
        var logger = services.GetRequiredService<ILogger<Function>>();

        await using var scope = services.CreateAsyncScope();
        var claimer = scope.ServiceProvider.GetRequiredService<WebhookClaimer>();
        var processed = await claimer.ClaimAndEnqueueAsync(settings.BatchSize, settings.Lease);

        if (processed > 0)
            logger.LogInformation("WebhookClaim procesó {Count} entregas", processed);

        return processed;
    }
}
