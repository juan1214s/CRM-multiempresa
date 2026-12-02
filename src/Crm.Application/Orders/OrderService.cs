using Crm.Domain;

namespace Crm.Application;

public sealed class OrderService(
    IOrderRepository orders,
    ICustomerRepository customers,
    IAccountRepository accounts,
    IUnitOfWork unitOfWork,
    ICurrentAccount currentAccount)
{
    public sealed record RegisterResult(OrderResponse Order, bool Created);

    // Idempotente por externalId: la tienda puede reintentar el mismo POST sin duplicar la orden
    // ni generar eventos. La segunda vez devuelve la orden ya guardada y Created = false.
    public async Task<RegisterResult> RegisterAsync(CreateOrderRequest request, CancellationToken cancellationToken = default)
    {
        var externalId = request.ExternalId?.Trim() ?? "";
        var existing = string.IsNullOrEmpty(externalId) ? null : await orders.GetByExternalIdAsync(externalId, cancellationToken);
        if (existing is not null)
            return new RegisterResult(ToResponse(existing), Created: false);

        var customer = await customers.GetByIdAsync(request.CustomerId, cancellationToken)
            ?? throw new NotFoundException($"No existe el cliente {request.CustomerId}.");
        var account = await accounts.GetByIdAsync(currentAccount.AccountId, cancellationToken)
            ?? throw new NotFoundException("La cuenta no existe.");

        var status = string.IsNullOrWhiteSpace(request.Status)
            ? OrderStatus.Pending
            : EnumText.Parse<OrderStatus>(request.Status, "Estado de orden desconocido.");
        var items = (request.Items ?? [])
            .Select(i => new OrderItemData(i.Sku, i.ProductName, i.UnitPrice, i.Quantity))
            .ToList();

        var order = Order.Create(
            account, customer, externalId, status, request.Currency, items, request.Subtotal,
            request.Tax, request.ShippingCost, request.DiscountTotal, request.Total,
            request.PaymentReference, request.PlacedAt);
        orders.Add(order);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConflictException)
        {
            // Dos reintentos simultáneos pasaron la comprobación de arriba a la vez: el índice
            // único (account_id, external_id) rechazó el segundo. Para la tienda sigue siendo
            // un reintento, así que le devuelvo la orden que ganó en vez de un 409.
            var winner = await orders.GetByExternalIdAsync(externalId, cancellationToken);
            if (winner is null)
                throw;
            return new RegisterResult(ToResponse(winner), Created: false);
        }

        return new RegisterResult(ToResponse(order), Created: true);
    }

    public async Task<OrderResponse> GetAsync(long id, CancellationToken cancellationToken = default) =>
        ToResponse(await LoadAsync(id, cancellationToken));

    public async Task<PagedResult<OrderSummaryResponse>> ListAsync(OrderSearchRequest search, CancellationToken cancellationToken = default)
    {
        OrderStatus? status = string.IsNullOrWhiteSpace(search.Status)
            ? null
            : EnumText.Parse<OrderStatus>(search.Status, "Estado de orden desconocido.");
        var paging = Paging.From(search.Page, search.PageSize);

        var (items, total) = await orders.ListAsync(search.CustomerId, status, paging, cancellationToken);
        return new PagedResult<OrderSummaryResponse>(items.Select(ToSummary).ToList(), paging.Page, paging.PageSize, total);
    }

    public async Task<PagedResult<OrderSummaryResponse>> ListForCustomerAsync(
        long customerId, int? page, int? pageSize, CancellationToken cancellationToken = default)
    {
        _ = await customers.GetByIdAsync(customerId, cancellationToken)
            ?? throw new NotFoundException($"No existe el cliente {customerId}.");
        return await ListAsync(new OrderSearchRequest(customerId, null, page, pageSize), cancellationToken);
    }

    public async Task<OrderResponse> ChangeStatusAsync(long id, ChangeOrderStatusRequest request, CancellationToken cancellationToken = default)
    {
        var order = await LoadAsync(id, cancellationToken);
        order.ChangeStatus(EnumText.Parse<OrderStatus>(request.Status, "Estado de orden desconocido."));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToResponse(order);
    }

    private async Task<Order> LoadAsync(long id, CancellationToken cancellationToken) =>
        await orders.GetByIdAsync(id, cancellationToken)
        ?? throw new NotFoundException($"No existe la orden {id}.");

    private static OrderResponse ToResponse(Order o) => new(
        o.Id, o.CustomerId, o.ExternalId, EnumText.ToText(o.Status), o.Currency,
        o.Subtotal, o.Tax, o.ShippingCost, o.DiscountTotal, o.Total, o.PaymentReference, o.PlacedAt,
        o.Items.OrderBy(i => i.Id).Select(i => new OrderItemResponse(i.Sku, i.ProductName, i.UnitPrice, i.Quantity, i.LineTotal)).ToList());

    private static OrderSummaryResponse ToSummary(Order o) => new(
        o.Id, o.CustomerId, o.ExternalId, EnumText.ToText(o.Status), o.Currency, o.Total, o.PlacedAt);
}
