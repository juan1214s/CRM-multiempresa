using Crm.Application;

namespace Crm.Api;

public static class WebhookEndpoints
{
    public static IEndpointRouteBuilder MapWebhookEndpoints(this IEndpointRouteBuilder app)
    {
        // Solo la sesión de un admin: una suscripción decide a qué URL salen los datos de los clientes.
        // Con una API key (aunque sea de la tienda) o como member responde 403, igual que /api/api-keys:
        // una key filtrada no debe poder suscribir una URL propia y recibir cada cliente nuevo.
        var group = app.MapGroup("/api/webhooks").WithTags("Webhooks").RequireAdmin();

        group.MapPost("/subscriptions", async (CreateSubscriptionRequest request, WebhookService service, CancellationToken ct) =>
            {
                var created = await service.CreateSubscriptionAsync(request, ct);
                return Results.Created("/api/webhooks/subscriptions", created);
            })
            .WithName("CreateWebhookSubscription")
            .WithSummary("Crea una suscripción de webhooks.")
            .WithDescription(
                "url debe ser https; eventTypes es una lista de tipos área.acción, o * para todos. " +
                "Devuelve el secreto para verificar la firma X-Webhook-Signature: solo aparece en esta respuesta. " +
                "Desde ese momento, cada evento de la empresa que coincida crea una entrega pendiente. " +
                "El envío real está apagado: las entregas quedan registradas, pero nada sale por HTTP. No levanta eventos.")
            .Produces<CreatedSubscriptionResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/subscriptions", async (WebhookService service, CancellationToken ct) =>
                Results.Ok(await service.ListSubscriptionsAsync(ct)))
            .WithName("ListWebhookSubscriptions")
            .WithSummary("Suscripciones de la empresa, sin secretos.")
            .WithDescription("Incluye las desactivadas, con active en false. El secreto nunca vuelve a aparecer. No levanta eventos.")
            .Produces<IReadOnlyList<SubscriptionResponse>>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapDelete("/subscriptions/{id:long}", async (long id, WebhookService service, CancellationToken ct) =>
            {
                await service.DeactivateAsync(id, ct);
                return Results.NoContent();
            })
            .WithName("DeactivateWebhookSubscription")
            .WithSummary("Desactiva una suscripción.")
            .WithDescription(
                "No la borra: deja de recibir entregas nuevas y el despachador ignora sus entregas pendientes. " +
                "Las entregas registradas se conservan. Desactivar dos veces responde 204. No levanta eventos.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/deliveries", async ([AsParameters] DeliverySearchRequest search, WebhookService service, CancellationToken ct) =>
                Results.Ok(await service.ListDeliveriesAsync(search, ct)))
            .WithName("ListWebhookDeliveries")
            .WithSummary("Entregas de webhooks de la empresa, las más nuevas primero.")
            .WithDescription("Filtros: status (pending, delivered o failed) y take (por defecto 50, máximo 200). No levanta eventos.")
            .Produces<IReadOnlyList<DeliveryResponse>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return app;
    }
}
