namespace Crm.Domain;

// Un registro de lo que ya pasó en la tienda: el CRM no cobra, no envía ni maneja inventario,
// solo recuerda qué compró cada cliente y cómo avanzó la orden.
public sealed class Order : AggregateRoot, IAccountScoped
{
    public const int ExternalIdMaxLength = 100;
    public const int PaymentReferenceMaxLength = 100;

    private readonly List<OrderItem> _items = [];

    private Order() { }

    public long AccountId { get; private set; }
    public long CustomerId { get; private set; }
    public string ExternalId { get; private set; } = null!;
    public OrderStatus Status { get; private set; }
    public string Currency { get; private set; } = null!;
    public decimal Subtotal { get; private set; }
    public decimal Tax { get; private set; }
    public decimal ShippingCost { get; private set; }
    public decimal DiscountTotal { get; private set; }
    public decimal Total { get; private set; }
    public string? PaymentReference { get; private set; }
    public DateTimeOffset PlacedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<OrderItem> Items => _items;

    // Recibe la cuenta y el cliente ya cargados: la moneda se compara con la de la cuenta,
    // y el cliente tuvo que pasar el filtro por cuenta para llegar aquí.
    public static Order Create(
        Account account, Customer customer, string externalId, OrderStatus status, string currency,
        IReadOnlyCollection<OrderItemData> items, decimal? subtotal, decimal tax, decimal shippingCost,
        decimal discountTotal, decimal total, string? paymentReference, DateTimeOffset placedAt)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(customer);
        if (customer.AccountId != account.Id)
            throw new DomainException("El cliente pertenece a otra cuenta.");
        if (!Enum.IsDefined(status))
            throw new DomainException("Estado de orden desconocido.");

        var normalizedCurrency = currency?.Trim().ToUpperInvariant();
        if (normalizedCurrency != account.Currency)
            throw new DomainException($"La moneda de la orden debe ser la de la cuenta ({account.Currency}).");

        if (items is null || items.Count == 0)
            throw new DomainException("La orden debe tener al menos un ítem.");

        var orderItems = items.Select(i => OrderItem.Create(i.Sku, i.ProductName, i.UnitPrice, i.Quantity)).ToList();
        var computedSubtotal = Money.Round(orderItems.Sum(i => i.LineTotal));
        if (subtotal is not null && Money.Round(subtotal.Value) != computedSubtotal)
            throw new DomainException($"El subtotal no cuadra: la suma de los ítems es {computedSubtotal}.");

        var order = new Order
        {
            AccountId = account.Id,
            CustomerId = customer.Id,
            ExternalId = Text.Required(externalId, "externalId", ExternalIdMaxLength),
            Status = status,
            Currency = normalizedCurrency,
            Subtotal = computedSubtotal,
            Tax = Money.NonNegative(tax, "tax"),
            ShippingCost = Money.NonNegative(shippingCost, "shippingCost"),
            DiscountTotal = Money.NonNegative(discountTotal, "discountTotal"),
            PaymentReference = Text.Optional(paymentReference, "paymentReference", PaymentReferenceMaxLength),
            PlacedAt = placedAt.ToUniversalTime(),
            CreatedAt = DateTimeOffset.UtcNow
        };
        order.UpdatedAt = order.CreatedAt;
        order._items.AddRange(orderItems);

        var expectedTotal = order.Subtotal + order.Tax + order.ShippingCost - order.DiscountTotal;
        var givenTotal = Money.Round(total);
        if (givenTotal != expectedTotal)
            throw new DomainException($"El total no cuadra: subtotal + tax + shippingCost - discountTotal = {expectedTotal}.");
        if (givenTotal < 0)
            throw new DomainException("El total no puede ser negativo.");
        order.Total = givenTotal;

        order.Raise(new DomainEvent("order.created",
            () => new
            {
                orderId = order.Id, order.ExternalId, status = EnumName(order.Status), order.Currency,
                order.Total, items = order._items.Count
            },
            () => order.CustomerId));
        return order;
    }

    public void ChangeStatus(OrderStatus newStatus)
    {
        if (!Enum.IsDefined(newStatus) || !OrderStatusRules.CanTransition(Status, newStatus))
            throw new DomainException($"La orden no puede pasar de {EnumName(Status)} a {EnumName(newStatus)}.");

        var from = Status;
        Status = newStatus;
        UpdatedAt = DateTimeOffset.UtcNow;
        Raise(new DomainEvent("order.status_changed",
            () => new { orderId = Id, ExternalId, from = EnumName(from), to = EnumName(newStatus) },
            () => CustomerId));
    }

    private static string EnumName(OrderStatus status) => status.ToString().ToLowerInvariant();
}
