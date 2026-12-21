namespace Crm.Infrastructure;

// Sección Webhooks de la configuración (appsettings.json o variables de entorno Webhooks__*).
public sealed class WebhookOptions
{
    public const string SectionName = "Webhooks";

    public int BatchSize { get; set; } = 50;

    // Cuánto espera la respuesta de un receptor antes de darlo por fallido.
    public int TimeoutSeconds { get; set; } = 10;

    // URL de la cola SQS donde Crm.Lambda.WebhookClaim publica los ids de entrega.
    // Solo se valida al encolar: Crm.Api y Crm.Lambda.WebhookDeliver no la necesitan.
    public string? SqsQueueUrl { get; set; }

    // Cuánto dura la reserva de una entrega reclamada. Debe superar el tiempo que el mensaje
    // puede esperar en SQS más lo que tarda Crm.Lambda.WebhookDeliver en procesarlo.
    // Si vence antes, otro reclamo podría volver a encolar una entrega que todavía se está enviando.
    public int LeaseSeconds { get; set; } = 300;
    public TimeSpan Lease => TimeSpan.FromSeconds(Math.Max(LeaseSeconds, 1));
}
