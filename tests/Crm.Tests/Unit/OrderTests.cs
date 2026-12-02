using System.Reflection;
using Crm.Domain;

namespace Crm.Tests;

public class OrderTests
{
    private static readonly Account Account = WithId(Account.Create("Aurora", "COP"), 5);
    private static readonly Customer Customer = Customer.Create(5, "ana@correo.com", "Ana", null, null);

    private static readonly OrderItemData[] TwoShirts = [new("CAM-AZ-M", "Camiseta azul M", 49900m, 2)];

    private static Order NewOrder(
        OrderStatus status = OrderStatus.Pending, string currency = "COP", OrderItemData[]? items = null,
        decimal? subtotal = null, decimal tax = 0, decimal shipping = 0, decimal discount = 0, decimal total = 99800m) =>
        Order.Create(Account, Customer, "SHOP-1", status, currency, items ?? TwoShirts, subtotal, tax, shipping, discount,
            total, null, DateTimeOffset.UtcNow);

    [Fact]
    public void Create_ComputesLineTotalsAndSubtotal()
    {
        var order = NewOrder(tax: 18962m, shipping: 12000m, discount: 10000m, total: 120762m);

        Assert.Equal(99800m, order.Subtotal);
        Assert.Equal(99800m, Assert.Single(order.Items).LineTotal);
        Assert.Equal(120762m, order.Total);
        Assert.Equal("order.created", Assert.Single(order.DomainEvents).Type);
    }

    [Fact]
    public void Create_RejectsTotalThatDoesNotAddUp()
    {
        Assert.Throws<DomainException>(() => NewOrder(tax: 100m, total: 99800m));
    }

    [Fact]
    public void Create_RejectsSubtotalDifferentFromItems()
    {
        Assert.Throws<DomainException>(() => NewOrder(subtotal: 99000m));
    }

    [Fact]
    public void Create_RoundsAmountsAwayFromZero()
    {
        // Con el redondeo bancario de .NET, 2.345 sería 2.34 y 0.125 sería 0.12.
        var order = NewOrder(items: [new("X", "Producto", 2.345m, 1)], tax: 0.125m, total: 2.48m);

        Assert.Equal(2.35m, order.Items.Single().UnitPrice);
        Assert.Equal(0.13m, order.Tax);
        Assert.Equal(2.48m, order.Total);
    }

    [Fact]
    public void Create_RejectsCurrencyDifferentFromAccount()
    {
        Assert.Throws<DomainException>(() => NewOrder(currency: "USD"));
    }

    [Fact]
    public void Create_AcceptsAccountCurrencyInLowercase()
    {
        Assert.Equal("COP", NewOrder(currency: "cop").Currency);
    }

    [Fact]
    public void Create_RejectsOrderWithoutItems()
    {
        Assert.Throws<DomainException>(() => NewOrder(items: []));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_RejectsNonPositiveQuantity(int quantity)
    {
        Assert.Throws<DomainException>(() => NewOrder(items: [new("X", "Producto", 10m, quantity)], total: 0m));
    }

    [Fact]
    public void Create_RejectsNegativeAmounts()
    {
        Assert.Throws<DomainException>(() => NewOrder(tax: -1m, total: 99799m));
        Assert.Throws<DomainException>(() => NewOrder(discount: 100000m, total: -200m));
    }

    [Fact]
    public void Create_RejectsCustomerFromOtherAccount()
    {
        var stranger = Customer.Create(99, "x@correo.com", null, null, null);
        Assert.Throws<DomainException>(() =>
            Order.Create(Account, stranger, "SHOP-1", OrderStatus.Pending, "COP", TwoShirts, null, 0, 0, 0, 99800m, null, DateTimeOffset.UtcNow));
    }

    [Theory]
    [InlineData(OrderStatus.Pending)]
    [InlineData(OrderStatus.Delivered)]
    [InlineData(OrderStatus.Refunded)]
    public void Create_AcceptsAnyInitialStatus(OrderStatus status)
    {
        Assert.Equal(status, NewOrder(status).Status);
    }

    public static TheoryData<OrderStatus, OrderStatus, bool> Transitions()
    {
        var allowed = new HashSet<(OrderStatus, OrderStatus)>
        {
            (OrderStatus.Pending, OrderStatus.Paid), (OrderStatus.Pending, OrderStatus.Cancelled),
            (OrderStatus.Paid, OrderStatus.Shipped), (OrderStatus.Paid, OrderStatus.Cancelled), (OrderStatus.Paid, OrderStatus.Refunded),
            (OrderStatus.Shipped, OrderStatus.Delivered), (OrderStatus.Shipped, OrderStatus.Refunded),
            (OrderStatus.Delivered, OrderStatus.Refunded)
        };
        var data = new TheoryData<OrderStatus, OrderStatus, bool>();
        foreach (var from in Enum.GetValues<OrderStatus>())
        foreach (var to in Enum.GetValues<OrderStatus>())
            data.Add(from, to, allowed.Contains((from, to)));
        return data;
    }

    // Recorre las 36 combinaciones: cualquier transición que no esté en la tabla de la guía debe fallar.
    [Theory]
    [MemberData(nameof(Transitions))]
    public void ChangeStatus_OnlyAllowsDocumentedTransitions(OrderStatus from, OrderStatus to, bool allowed)
    {
        var order = NewOrder(from);
        order.ClearDomainEvents();

        if (allowed)
        {
            order.ChangeStatus(to);
            Assert.Equal(to, order.Status);
            Assert.Equal("order.status_changed", Assert.Single(order.DomainEvents).Type);
        }
        else
        {
            Assert.Throws<DomainException>(() => order.ChangeStatus(to));
            Assert.Equal(from, order.Status);
            Assert.Empty(order.DomainEvents);
        }
    }

    [Fact]
    public void SetMarketingConsent_WithSameValue_RaisesNoEvent()
    {
        var customer = Customer.Create(5, "rosa@correo.com", null, null, null);
        customer.ClearDomainEvents();

        customer.SetMarketingConsent(false);
        Assert.Empty(customer.DomainEvents);
        Assert.Null(customer.MarketingConsentAt);

        customer.SetMarketingConsent(true);
        customer.SetMarketingConsent(true);
        Assert.True(customer.MarketingConsent);
        Assert.NotNull(customer.MarketingConsentAt);
        Assert.Equal("customer.consent_changed", Assert.Single(customer.DomainEvents).Type);
    }

    // El Id lo asigna Postgres; en una prueba sin base se fija por reflexión.
    private static T WithId<T>(T entity, long id) where T : Entity
    {
        typeof(Entity).GetProperty(nameof(Entity.Id))!.SetValue(entity, id);
        return entity;
    }
}
