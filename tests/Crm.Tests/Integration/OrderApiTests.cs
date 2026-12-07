using System.Net;
using System.Net.Http.Json;
using Crm.Application;

namespace Crm.Tests;

[Collection(IntegrationCollection.Name)]
public class OrderApiTests(CrmApiFactory factory)
{
    [Fact]
    public async Task Register_CreatesOrderWithItemsAndEvent()
    {
        var api = await factory.NewAccountClientAsync();
        var customerId = await CreateCustomerAsync(api);

        var response = await api.PostAsJsonAsync("/api/orders", NewOrder(customerId, "SHOP-1", tax: 19m, shipping: 5m, discount: 4m, total: 120m,
            items: [new("CAM-AZ-M", "Camiseta azul M", 25m, 2), new("GOR-01", "Gorra", 50m, 1)]));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var order = (await response.Content.ReadFromJsonAsync<OrderResponse>())!;
        Assert.Equal($"/api/orders/{order.Id}", response.Headers.Location!.OriginalString);
        Assert.Equal(100m, order.Subtotal);
        Assert.Equal(2, order.Items.Count);
        Assert.Equal(50m, order.Items[0].LineTotal);
        Assert.Contains("order.created", await EventTypesAsync(api, customerId));

        var fetched = (await api.GetFromJsonAsync<OrderResponse>($"/api/orders/{order.Id}"))!;
        Assert.Equal("SHOP-1", fetched.ExternalId);
        Assert.Equal(2, fetched.Items.Count);
    }

    [Fact]
    public async Task Register_SameExternalIdTwice_Returns200WithoutDuplicatesOrEvents()
    {
        var api = await factory.NewAccountClientAsync();
        var customerId = await CreateCustomerAsync(api);
        var request = NewOrder(customerId, "SHOP-REINTENTO");

        var first = await api.PostAsJsonAsync("/api/orders", request);
        var second = await api.PostAsJsonAsync("/api/orders", request);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(
            (await first.Content.ReadFromJsonAsync<OrderResponse>())!.Id,
            (await second.Content.ReadFromJsonAsync<OrderResponse>())!.Id);
        Assert.Equal(1, (await ListOrdersAsync(api, $"?customerId={customerId}")).Total);
        Assert.Single(await EventTypesAsync(api, customerId), t => t == "order.created");
    }

    [Fact]
    public async Task Register_SameExternalIdInOtherAccount_IsADifferentOrder()
    {
        var a = await factory.NewAccountClientAsync("Empresa A");
        var b = await factory.NewAccountClientAsync("Empresa B");

        var inA = await a.PostAsJsonAsync("/api/orders", NewOrder(await CreateCustomerAsync(a), "SHOP-COMPARTIDO"));
        var inB = await b.PostAsJsonAsync("/api/orders", NewOrder(await CreateCustomerAsync(b), "SHOP-COMPARTIDO"));

        Assert.Equal(HttpStatusCode.Created, inA.StatusCode);
        Assert.Equal(HttpStatusCode.Created, inB.StatusCode);
    }

    [Fact]
    public async Task Register_RejectsBadTotalsCurrencyOrMissingItems()
    {
        var api = await factory.NewAccountClientAsync();
        var customerId = await CreateCustomerAsync(api);

        var badTotal = await api.PostAsJsonAsync("/api/orders", NewOrder(customerId, "X-1", total: 99m));
        var badCurrency = await api.PostAsJsonAsync("/api/orders", NewOrder(customerId, "X-2", currency: "EUR"));
        var noItems = await api.PostAsJsonAsync("/api/orders", NewOrder(customerId, "X-3", items: []));
        var badStatus = await api.PostAsJsonAsync("/api/orders", NewOrder(customerId, "X-4", status: "enviada"));

        Assert.Equal(HttpStatusCode.BadRequest, badTotal.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badCurrency.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noItems.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badStatus.StatusCode);
        Assert.Equal(0, (await ListOrdersAsync(api, "")).Total);
    }

    [Fact]
    public async Task Register_ForMissingCustomer_Returns404()
    {
        var api = await factory.NewAccountClientAsync();

        var response = await api.PostAsJsonAsync("/api/orders", NewOrder(999_999_999, "X-1"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task OrderFromOtherAccount_Returns404()
    {
        var owner = await factory.NewAccountClientAsync("Empresa A");
        var other = await factory.NewAccountClientAsync("Empresa B");
        var order = await RegisterAsync(owner, await CreateCustomerAsync(owner), "SHOP-PRIVADA");

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/orders/{order.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await other.PostAsJsonAsync($"/api/orders/{order.Id}/status", new ChangeOrderStatusRequest("paid"))).StatusCode);
        Assert.Equal(0, (await ListOrdersAsync(other, "")).Total);
    }

    [Fact]
    public async Task ChangeStatus_FollowsTransitionsAndRecordsFromTo()
    {
        var api = await factory.NewAccountClientAsync();
        var customerId = await CreateCustomerAsync(api);
        var order = await RegisterAsync(api, customerId, "SHOP-ESTADOS");

        var paid = await api.PostAsJsonAsync($"/api/orders/{order.Id}/status", new ChangeOrderStatusRequest("paid"));
        var invalid = await api.PostAsJsonAsync($"/api/orders/{order.Id}/status", new ChangeOrderStatusRequest("pending"));

        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        Assert.Equal("paid", (await paid.Content.ReadFromJsonAsync<OrderResponse>())!.Status);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var timeline = (await api.GetFromJsonAsync<PagedResult<TimelineItemResponse>>($"/api/customers/{customerId}/timeline"))!;
        var change = Assert.Single(timeline.Items, i => i.Type == "order.status_changed");
        Assert.Equal("pending", change.Data.GetProperty("from").GetString());
        Assert.Equal("paid", change.Data.GetProperty("to").GetString());
    }

    [Fact]
    public async Task CustomerSummary_ExcludesCancelledAndRefunded()
    {
        var api = await factory.NewAccountClientAsync();
        var customerId = await CreateCustomerAsync(api);
        await RegisterAsync(api, customerId, "S-PAID", "paid", 100m, DateTimeOffset.Parse("2026-11-01T00:00:00Z"));
        await RegisterAsync(api, customerId, "S-DELIVERED", "delivered", 50m, DateTimeOffset.Parse("2026-11-02T00:00:00Z"));
        await RegisterAsync(api, customerId, "S-PENDING", "pending", 30m, DateTimeOffset.Parse("2026-11-03T00:00:00Z"));
        await RegisterAsync(api, customerId, "S-CANCELLED", "cancelled", 1000m, DateTimeOffset.Parse("2026-11-04T00:00:00Z"));
        await RegisterAsync(api, customerId, "S-REFUNDED", "refunded", 2000m, DateTimeOffset.Parse("2026-11-05T00:00:00Z"));

        var detail = (await api.GetFromJsonAsync<CustomerDetailResponse>($"/api/customers/{customerId}"))!;

        Assert.Equal(5, detail.OrdersCount);
        Assert.Equal(150m, detail.TotalSpent);
        Assert.Equal(DateTimeOffset.Parse("2026-11-05T00:00:00Z"), detail.LastOrderAt);
    }

    [Fact]
    public async Task CustomerWithoutOrders_HasEmptySummary()
    {
        var api = await factory.NewAccountClientAsync();
        var customerId = await CreateCustomerAsync(api);

        var detail = (await api.GetFromJsonAsync<CustomerDetailResponse>($"/api/customers/{customerId}"))!;

        Assert.Equal(0, detail.OrdersCount);
        Assert.Equal(0m, detail.TotalSpent);
        Assert.Null(detail.LastOrderAt);
    }

    [Fact]
    public async Task CustomerList_CarriesEachCustomersSummary_LikeTheDetail()
    {
        var api = await factory.NewAccountClientAsync();
        var buyer = await CreateCustomerAsync(api);
        var noOrders = await CreateCustomerAsync(api);
        await RegisterAsync(api, buyer, "L-PAID", "paid", 100m, DateTimeOffset.Parse("2026-11-01T00:00:00Z"));
        await RegisterAsync(api, buyer, "L-REFUNDED", "refunded", 2000m, DateTimeOffset.Parse("2026-11-03T00:00:00Z"));

        // Otra empresa con órdenes: no debe sumar nada a los resúmenes de esta.
        var other = await factory.NewAccountClientAsync("Otra empresa");
        await RegisterAsync(other, await CreateCustomerAsync(other), "L-AJENA", "paid", 999m, DateTimeOffset.Parse("2026-11-02T00:00:00Z"));

        var list = (await api.GetFromJsonAsync<PagedResult<CustomerSummaryResponse>>("/api/customers"))!;

        var withOrders = Assert.Single(list.Items, c => c.Id == buyer);
        Assert.Equal(2, withOrders.OrdersCount);
        Assert.Equal(100m, withOrders.TotalSpent);
        Assert.Equal(DateTimeOffset.Parse("2026-11-03T00:00:00Z"), withOrders.LastOrderAt);

        var empty = Assert.Single(list.Items, c => c.Id == noOrders);
        Assert.Equal(0, empty.OrdersCount);
        Assert.Equal(0m, empty.TotalSpent);
        Assert.Null(empty.LastOrderAt);
    }

    [Fact]
    public async Task MinSpent_ReturnsOnlyCustomersAboveThreshold()
    {
        var api = await factory.NewAccountClientAsync();
        var big = await CreateCustomerAsync(api);
        var small = await CreateCustomerAsync(api);
        var onlyRefunded = await CreateCustomerAsync(api);
        var none = await CreateCustomerAsync(api);
        await RegisterAsync(api, big, "M-1", "paid", 300m);
        await RegisterAsync(api, big, "M-2", "shipped", 200m);
        await RegisterAsync(api, small, "M-3", "delivered", 100m);
        await RegisterAsync(api, onlyRefunded, "M-4", "refunded", 900m);

        Assert.Equal([big], await CustomerIdsAsync(api, "?minSpent=500"));
        Assert.Equal(new[] { big, small }.Order(), await CustomerIdsAsync(api, "?minSpent=100"));
        Assert.Equal(new[] { big, small, onlyRefunded, none }.Order(), await CustomerIdsAsync(api, "?minSpent=0"));
        Assert.Equal(HttpStatusCode.BadRequest, (await api.GetAsync("/api/customers?minSpent=-1")).StatusCode);
    }

    [Fact]
    public async Task CustomerOrders_AreNewestFirst()
    {
        var api = await factory.NewAccountClientAsync();
        var customerId = await CreateCustomerAsync(api);
        await RegisterAsync(api, customerId, "OLD", placedAt: DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        await RegisterAsync(api, customerId, "NEW", placedAt: DateTimeOffset.Parse("2026-06-01T00:00:00Z"));

        var page = (await api.GetFromJsonAsync<PagedResult<OrderSummaryResponse>>($"/api/customers/{customerId}/orders"))!;

        Assert.Equal(["NEW", "OLD"], page.Items.Select(o => o.ExternalId));
    }

    [Fact]
    public async Task Consent_SameValueTwice_RecordsSingleEvent()
    {
        var api = await factory.NewAccountClientAsync();
        var customerId = await CreateCustomerAsync(api);

        var first = await api.PutAsJsonAsync($"/api/customers/{customerId}/consent", new SetConsentRequest(true));
        await api.PutAsJsonAsync($"/api/customers/{customerId}/consent", new SetConsentRequest(true));

        var detail = (await first.Content.ReadFromJsonAsync<CustomerDetailResponse>())!;
        Assert.True(detail.MarketingConsent);
        Assert.NotNull(detail.MarketingConsentAt);
        Assert.Single(await EventTypesAsync(api, customerId), t => t == "customer.consent_changed");
    }

    private static CreateOrderRequest NewOrder(
        long customerId, string externalId, string? status = null, string currency = "USD",
        OrderItemRequest[]? items = null, decimal tax = 0, decimal shipping = 0, decimal discount = 0,
        decimal? total = null, DateTimeOffset? placedAt = null)
    {
        items ??= [new("SKU-1", "Producto", 10m, 1)];
        var subtotal = items.Sum(i => i.UnitPrice * i.Quantity);
        return new CreateOrderRequest(
            customerId, externalId, status, currency, items, null, tax, shipping, discount,
            total ?? subtotal + tax + shipping - discount, null, placedAt ?? DateTimeOffset.UtcNow);
    }

    private static async Task<OrderResponse> RegisterAsync(
        HttpClient api, long customerId, string externalId, string? status = null, decimal amount = 10m, DateTimeOffset? placedAt = null)
    {
        var response = await api.PostAsJsonAsync("/api/orders",
            NewOrder(customerId, externalId, status, items: [new("SKU-1", "Producto", amount, 1)], placedAt: placedAt));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<OrderResponse>())!;
    }

    private static async Task<long> CreateCustomerAsync(HttpClient api)
    {
        var response = await api.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(TestApi.UniqueEmail()));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CustomerDetailResponse>())!.Id;
    }

    private static async Task<PagedResult<OrderSummaryResponse>> ListOrdersAsync(HttpClient api, string query) =>
        (await api.GetFromJsonAsync<PagedResult<OrderSummaryResponse>>($"/api/orders{query}"))!;

    private static async Task<long[]> CustomerIdsAsync(HttpClient api, string query) =>
        (await api.GetFromJsonAsync<PagedResult<CustomerSummaryResponse>>($"/api/customers{query}"))!
            .Items.Select(c => c.Id).Order().ToArray();

    private static async Task<string[]> EventTypesAsync(HttpClient api, long customerId) =>
        (await api.GetFromJsonAsync<PagedResult<TimelineItemResponse>>($"/api/customers/{customerId}/timeline?pageSize=100"))!
            .Items.Select(i => i.Type).ToArray();
}
