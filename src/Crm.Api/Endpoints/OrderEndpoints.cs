using Crm.Application;

namespace Crm.Api;

public static class OrderEndpoints
{
    public static IEndpointRouteBuilder MapOrderEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/orders").WithTags("Órdenes");

        group.MapPost("/", async (CreateOrderRequest request, OrderService service, CancellationToken ct) =>
            {
                var result = await service.RegisterAsync(request, ct);
                return result.Created
                    ? Results.Created($"/api/orders/{result.Order.Id}", result.Order)
                    : Results.Ok(result.Order);
            })
            .WithName("RegisterOrder")
            .WithSummary("Registra una orden que envía la tienda.")
            .WithDescription(
                "Idempotente por externalId: si ya existe una orden con ese externalId en la empresa, responde 200 con la orden guardada, " +
                "sin duplicarla ni generar eventos; si es nueva, responde 201. La moneda debe ser la de la empresa, debe haber al menos un ítem, " +
                "los montos se redondean a 2 decimales (AwayFromZero), el subtotal (si se envía) debe ser la suma de los ítems y " +
                "total = subtotal + tax + shippingCost - discountTotal. El estado inicial puede ser cualquiera. Levanta order.created.")
            .Produces<OrderResponse>(StatusCodes.Status201Created)
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/", async ([AsParameters] OrderSearchRequest search, OrderService service, CancellationToken ct) =>
                Results.Ok(await service.ListAsync(search, ct)))
            .WithName("ListOrders")
            .WithSummary("Lista paginada de órdenes de la empresa.")
            .WithDescription(
                "Filtros opcionales, combinados con Y: q (dígitos = id del cliente, con @ = email, si no = apellido), customerId, " +
                "externalId y paymentReference (exactos), firstName, lastName y email del cliente (parciales, sin distinguir mayúsculas), " +
                "phone (compara solo dígitos), status (uno o varios separados por coma), placedFrom/placedTo y updatedFrom/updatedTo " +
                "(ISO 8601 con zona; from incluido, to excluido). Los filtros por datos del cliente incluyen las órdenes de clientes borrados. " +
                "Cada orden trae el email y el nombre actuales del cliente. De la compra más reciente a la más antigua. " +
                "Responde 400 si un estado no existe, un rango está invertido, un texto está vacío o supera 100 caracteres, " +
                "o phone no tiene dígitos. page empieza en 1; pageSize vale 20 por defecto y como máximo 100. No levanta eventos.")
            .Produces<PagedResult<OrderSummaryResponse>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapGet("/{id:long}", async (long id, OrderService service, CancellationToken ct) =>
                Results.Ok(await service.GetAsync(id, ct)))
            .WithName("GetOrder")
            .WithSummary("Detalle de una orden con sus ítems.")
            .WithDescription("Una orden de otra empresa o inexistente responde 404. No levanta eventos.")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:long}/status", async (long id, ChangeOrderStatusRequest request, OrderService service, CancellationToken ct) =>
                Results.Ok(await service.ChangeStatusAsync(id, request, ct)))
            .WithName("ChangeOrderStatus")
            .WithSummary("Cambia el estado de la orden.")
            .WithDescription(
                "Transiciones permitidas: pending → paid o cancelled; paid → shipped, cancelled o refunded; " +
                "shipped → delivered o refunded; delivered → refunded. cancelled y refunded son finales. " +
                "Cualquier otra transición responde 400. Levanta order.status_changed con from y to.")
            .Produces<OrderResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        app.MapGet("/api/customers/{id:long}/orders", async (long id, int? page, int? pageSize, OrderService service, CancellationToken ct) =>
                Results.Ok(await service.ListForCustomerAsync(id, page, pageSize, ct)))
            .WithTags("Órdenes")
            .WithName("ListCustomerOrders")
            .WithSummary("Órdenes de un cliente, de la más reciente a la más antigua.")
            .WithDescription("Un cliente borrado, inexistente o de otra empresa responde 404. Paginado como el resto. No levanta eventos.")
            .Produces<PagedResult<OrderSummaryResponse>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        app.MapPut("/api/customers/{id:long}/consent", async (long id, SetConsentRequest request, CustomerService service, CancellationToken ct) =>
                Results.Ok(await service.SetMarketingConsentAsync(id, request, ct)))
            .WithTags("Clientes")
            .WithName("SetCustomerConsent")
            .WithSummary("Fija el consentimiento de marketing del cliente.")
            .WithDescription(
                "Guarda el valor y la fecha del cambio. Enviar el mismo valor que ya tiene no cambia nada ni genera evento. " +
                "Levanta customer.consent_changed solo si el valor cambió.")
            .Produces<CustomerDetailResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
