using Crm.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Crm.Infrastructure;

public sealed class WebhookOptions
{
    public const string SectionName = "Webhooks";

    // Apagado por defecto: con el sender de relleno, encenderlo solo gastaría intentos
    // y llevaría las entregas a "failed" sin haber enviado nada.
    public bool DispatcherEnabled { get; set; }
    public int PollIntervalSeconds { get; set; } = 30;
    public int BatchSize { get; set; } = 50;
}

public sealed class WebhookDispatcherWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<WebhookOptions> options,
    ILogger<WebhookDispatcherWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(settings.PollIntervalSeconds, 1)));

        do
        {
            try
            {
                // Un scope por vuelta: el DbContext es scoped y no debe vivir lo que vive el proceso.
                await using var scope = scopeFactory.CreateAsyncScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<WebhookDispatcher>();
                var processed = await dispatcher.DispatchDueAsync(settings.BatchSize, stoppingToken);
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
