using Crm.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Crm.Infrastructure;

public sealed class WebhookOptions
{
    public const string SectionName = "Webhooks";

    // Apagado por defecto: encendido, envía de verdad a las URLs de las suscripciones de la base.
    // En una Lambda debe quedar apagado: ahí no hay un proceso que viva entre peticiones, y reclamar
    // lo dispara EventBridge.
    public bool DispatcherEnabled { get; set; }
    public int PollIntervalSeconds { get; set; } = 30;
    public int BatchSize { get; set; } = 50;

    // Cuánto espera la respuesta de un receptor antes de darlo por fallido.
    public int TimeoutSeconds { get; set; } = 10;

    // Cuántas entregas se envían a la vez en este proceso. Cada una usa una conexión a la base mientras dura.
    public int MaxParallelDeliveries { get; set; } = 4;

    // Cuánto dura la reserva de una entrega reclamada. Debe superar lo que tarda el peor lote:
    // BatchSize / MaxParallelDeliveries * TimeoutSeconds (50 / 4 * 10 = 125 s con los valores por defecto).
    // Si vence antes, otro proceso podría volver a reclamar una entrega que todavía se está enviando.
    public int LeaseSeconds { get; set; } = 300;
}

// El reloj del despachador local: cada PollIntervalSeconds reclama las entregas que tocan, y la cola en
// memoria las entrega en este mismo proceso.
public sealed class WebhookDispatcherWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<WebhookOptions> options,
    ILogger<WebhookDispatcherWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(settings.PollIntervalSeconds, 1)));
        var lease = TimeSpan.FromSeconds(Math.Max(settings.LeaseSeconds, 1));

        do
        {
            try
            {
                // Un scope por vuelta: el DbContext es scoped y no debe vivir lo que vive el proceso.
                await using var scope = scopeFactory.CreateAsyncScope();
                var claimer = scope.ServiceProvider.GetRequiredService<WebhookClaimer>();
                var processed = await claimer.ClaimAndEnqueueAsync(settings.BatchSize, lease, stoppingToken);
                if (processed > 0)
                    logger.LogInformation("Despachador de webhooks: {Count} entregas procesadas", processed);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Un fallo (por ejemplo, la base caída) no debe detener el worker para siempre.
                logger.LogError(ex, "Falló una vuelta del despachador de webhooks");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
