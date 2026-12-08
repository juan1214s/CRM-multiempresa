using Crm.Domain;

namespace Crm.Application;

public sealed class OrderService(
    IOrderRepository orders,
    ICustomerRepository customers,
    IAccountRepository accounts,
    IUnitOfWork unitOfWork,
    ICurrentAccount currentAccount,
    IOrderSpecifications specifications)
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
        var paging = Paging.From(search.Page, search.PageSize);
        var (items, total) = await orders.ListAsync(BuildFilter(search), paging, cancellationToken);

        // Quién compró, en una sola consulta para toda la página y no una por fila.
        var contacts = await customers.GetContactsAsync(items.Select(o => o.CustomerId).Distinct().ToList(), cancellationToken);
        return new PagedResult<OrderSummaryResponse>(
            items.Select(o => ToSummary(o, contacts[o.CustomerId])).ToList(), paging.Page, paging.PageSize, total);
    }

    // Cada filtro presente suma una especificación con Y; sin filtros queda All, que no filtra nada.
    // Los filtros sobre el cliente se juntan en una sola especificación de Customer y se aplican
    // con una única subconsulta, en lugar de una por campo.
    private Specification<Order> BuildFilter(OrderSearchRequest search)
    {
        var filter = Specification<Order>.All;
        var customer = Specification<Customer>.All;

        if (search.CustomerId is { } customerId)
            filter = filter.And(new OrderCustomerIdSpecification(customerId));
        if (search.ExternalId is not null)
            filter = filter.And(new OrderExternalIdSpecification(search.ExternalId));
        if (search.PaymentReference is not null)
            filter = filter.And(new OrderPaymentReferenceSpecification(search.PaymentReference));
        if (search.Status is not null)
            filter = filter.And(new OrderStatusInSpecification(ParseStatuses(search.Status)));
        if (search.PlacedFrom is not null || search.PlacedTo is not null)
            filter = filter.And(new OrderPlacedBetweenSpecification(search.PlacedFrom, search.PlacedTo));
        if (search.UpdatedFrom is not null || search.UpdatedTo is not null)
            filter = filter.And(new OrderUpdatedBetweenSpecification(search.UpdatedFrom, search.UpdatedTo));

        if (search.FirstName is not null)
            customer = customer.And(new CustomerFirstNameSpecification(search.FirstName));
        if (search.LastName is not null)
            customer = customer.And(new CustomerLastNameSpecification(search.LastName));
        if (search.Email is not null)
            customer = customer.And(new CustomerEmailSpecification(search.Email));
        if (search.Phone is not null)
            customer = customer.And(new CustomerPhoneSpecification(search.Phone));

        if (search.Q is not null)
        {
            var q = search.Q.Trim();
            // Como en la pantalla: "Customer ID, Email or Last Name". Un número largo no es un id válido
            // y se busca como apellido, que simplemente no encontrará nada.
            if (q.Length > 0 && q.All(char.IsAsciiDigit) && long.TryParse(q, out var id))
                filter = filter.And(new OrderCustomerIdSpecification(id));
            else if (q.Contains('@'))
                customer = customer.And(new CustomerEmailSpecification(q, "q"));
            else
                customer = customer.And(new CustomerLastNameSpecification(q, "q"));
        }

        return ReferenceEquals(customer, Specification<Customer>.All)
            ? filter
            : filter.And(specifications.CustomerMatches(customer));
    }

    private static IEnumerable<OrderStatus> ParseStatuses(string statuses) =>
        statuses.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => EnumText.Parse<OrderStatus>(s, $"Estado de orden desconocido: {s}."))
            .ToList();

    public async Task<PagedResult<OrderSummaryResponse>> ListForCustomerAsync(
        long customerId, int? page, int? pageSize, CancellationToken cancellationToken = default)
    {
        _ = await customers.GetByIdAsync(customerId, cancellationToken)
            ?? throw new NotFoundException($"No existe el cliente {customerId}.");
        return await ListAsync(new OrderSearchRequest(CustomerId: customerId, Page: page, PageSize: pageSize), cancellationToken);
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

    private static OrderSummaryResponse ToSummary(Order o, CustomerContact customer) => new(
        o.Id, o.CustomerId, o.ExternalId, EnumText.ToText(o.Status), o.Currency, o.Total, o.PlacedAt,
        o.UpdatedAt, customer.Email, customer.FullName, customer.Deleted);
}
