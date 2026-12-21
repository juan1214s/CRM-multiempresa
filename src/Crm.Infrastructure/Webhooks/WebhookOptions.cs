namespace Crm.Infrastructure;

// Sección Webhooks de la configuración (appsettings.json o variables de entorno Webhooks__*).
public sealed class WebhookOptions
{
    public const string SectionName = "Webhooks";

    public int BatchSize { get; set; } = 50;

    // Cuánto espera la respuesta de un receptor antes de darlo por fallido.
    public int TimeoutSeconds { get; set; } = 10;

    // Cuántas entregas se envían a la vez en un proceso con InProcessWebhookQueue.
    // Cada una usa una conexión a la base mientras dura.
    public int MaxParallelDeliveries { get; set; } = 4;

    // Cuánto dura la reserva de una entrega reclamada. Debe superar lo que tarda el peor lote:
    // BatchSize / MaxParallelDeliveries * TimeoutSeconds (50 / 4 * 10 = 125 s con los valores por defecto).
    // Si vence antes, otro proceso podría volver a reclamar una entrega que todavía se está enviando.
    public int LeaseSeconds { get; set; } = 300;
    public TimeSpan Lease => TimeSpan.FromSeconds(Math.Max(LeaseSeconds, 1));
}
