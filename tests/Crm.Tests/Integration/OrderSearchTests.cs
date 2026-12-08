using System.Net;
using System.Net.Http.Json;
using Crm.Application;

namespace Crm.Tests;

// Filtros de GET /api/orders. Cada prueba arma su propia empresa con dos clientes y cinco órdenes
// en fechas, estados y pagos distintos, y comprueba qué órdenes devuelve cada filtro.
[Collection(IntegrationCollection.Name)]
public class OrderSearchTests(CrmApiFactory factory)
{
    private static readonly DateTimeOffset Day1 = DateTimeOffset.Parse("2026-11-01T10:00:00Z");

    private sealed record Shop(HttpClient Api, long Ana, long Luis);

    [Fact]
    public async Task PlacedRange_IncludesFromAndExcludesTo()
    {
        var shop = await SeedAsync();

        // Desde el día 2 a las 10:00 (incluido) hasta el día 4 a las 10:00 (excluido).
        var found = await ExternalIdsAsync(shop.Api,
            $"?placedFrom={Date(Day1.AddDays(1))}&placedTo={Date(Day1.AddDays(3))}");

        Assert.Equal(["A-3", "A-2"], found);
    }

    [Fact]
    public async Task PlacedRange_AcceptsAnyTimeZone()
    {
        var shop = await SeedAsync();
        // El día 1 a las 05:00 en Bogotá es el día 1 a las 10:00 UTC: la orden A-1 queda dentro.
        var from = new DateTimeOffset(2026, 11, 1, 5, 0, 0, TimeSpan.FromHours(-5));

        var found = await ExternalIdsAsync(shop.Api, $"?placedFrom={Date(from)}&placedTo={Date(from.AddHours(1))}");

        Assert.Equal(["A-1"], found);
    }

    [Fact]
    public async Task UpdatedRange_FindsOrdersThatChangedAfterADate()
    {
        var shop = await SeedAsync();
        var before = DateTimeOffset.UtcNow;
        await Task.Delay(50);
        var order = Assert.Single((await ListAsync(shop.Api, "?externalId=A-1")).Items);
        Assert.Equal(HttpStatusCode.OK,
            (await shop.Api.PostAsJsonAsync($"/api/orders/{order.Id}/status", new ChangeOrderStatusRequest("paid"))).StatusCode);

        var page = await ListAsync(shop.Api, $"?updatedFrom={Date(before)}");

        var changed = Assert.Single(page.Items);
        Assert.Equal("A-1", changed.ExternalId);
        Assert.True(changed.UpdatedAt > changed.PlacedAt);
    }

    [Fact]
    public async Task InvertedRange_Is400()
    {
        var shop = await SeedAsync();

        var response = await shop.Api.GetAsync($"/api/orders?placedFrom={Date(Day1.AddDays(3))}&placedTo={Date(Day1)}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ExternalIdAndPaymentReference_AreExact()
    {
        var shop = await SeedAsync();

        Assert.Equal(["A-2"], await ExternalIdsAsync(shop.Api, "?externalId=A-2"));
        Assert.Empty(await ExternalIdsAsync(shop.Api, "?externalId=A-"));
        Assert.Equal(["L-1"], await ExternalIdsAsync(shop.Api, "?paymentReference=pay_luis_1"));
        Assert.Empty(await ExternalIdsAsync(shop.Api, "?paymentReference=pay_luis"));
    }

    [Fact]
    public async Task CustomerFields_ArePartialAndCaseInsensitive()
    {
        var shop = await SeedAsync();

        Assert.Equal(["A-3", "A-2", "A-1"], await ExternalIdsAsync(shop.Api, "?firstName=AN"));
        Assert.Equal(["L-2", "L-1"], await ExternalIdsAsync(shop.Api, "?lastName=pÉrez"));
        Assert.Equal(["L-2", "L-1"], await ExternalIdsAsync(shop.Api, "?email=" + Uri.EscapeDataString("@TIENDA.com")));
        // Se ignoran espacios, guiones y paréntesis en los dos lados.
        Assert.Equal(["A-3", "A-2", "A-1"], await ExternalIdsAsync(shop.Api, "?phone=" + Uri.EscapeDataString("(300) 123-45")));
        Assert.Equal(["A-3", "A-2", "A-1"], await ExternalIdsAsync(shop.Api, "?firstName=ana&lastName=gómez"));
        Assert.Empty(await ExternalIdsAsync(shop.Api, "?firstName=ana&lastName=pérez"));
    }

    [Fact]
    public async Task QuickSearch_ByIdEmailOrLastName()
    {
        var shop = await SeedAsync();

        Assert.Equal(["L-2", "L-1"], await ExternalIdsAsync(shop.Api, $"?q={shop.Luis}"));
        Assert.Equal(["A-3", "A-2", "A-1"], await ExternalIdsAsync(shop.Api, "?q=" + Uri.EscapeDataString("ana@correo")));
        Assert.Equal(["A-3", "A-2", "A-1"], await ExternalIdsAsync(shop.Api, "?q=" + Uri.EscapeDataString("GÓMEZ")));
    }

    [Fact]
    public async Task Status_AcceptsOneOrSeveral_AndRejectsUnknown()
    {
        var shop = await SeedAsync();

        Assert.Equal(["L-2", "A-2"], await ExternalIdsAsync(shop.Api, "?status=paid"));
        Assert.Equal(["L-2", "A-3", "A-2"], await ExternalIdsAsync(shop.Api, "?status=paid,%20cancelled"));
        Assert.Equal(HttpStatusCode.BadRequest, (await shop.Api.GetAsync("/api/orders?status=paid,perdida")).StatusCode);
    }

    [Fact]
    public async Task Filters_CombineWithAnd_AndTotalCountsAllPages()
    {
        var shop = await SeedAsync();

        var page = await ListAsync(shop.Api, $"?firstName=ana&status=pending,paid&placedFrom={Date(Day1)}&pageSize=1");

        Assert.Equal(2, page.Total);
        Assert.Equal("A-2", Assert.Single(page.Items).ExternalId);
    }

    [Fact]
    public async Task Listing_IncludesTheCustomerNameAndEmail()
    {
        var shop = await SeedAsync();

        var order = Assert.Single((await ListAsync(shop.Api, "?externalId=L-1")).Items);

        Assert.Equal("luis@tienda.com", order.CustomerEmail);
        Assert.Equal("Luis Pérez", order.CustomerName);
        Assert.False(order.CustomerDeleted);
    }

    [Fact]
    public async Task DeletedCustomer_OrdersAreStillFoundAndMarked()
    {
        var shop = await SeedAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await shop.Api.DeleteAsync($"/api/customers/{shop.Luis}")).StatusCode);

        var page = await ListAsync(shop.Api, "?lastName=pérez");

        Assert.Equal(["L-2", "L-1"], page.Items.Select(o => o.ExternalId));
        Assert.All(page.Items, o =>
        {
            Assert.True(o.CustomerDeleted);
            Assert.Equal("Luis Pérez", o.CustomerName);
        });
    }

    [Fact]
    public async Task Filters_NeverReturnOrdersFromAnotherAccount()
    {
        var mine = await SeedAsync();
        var other = await SeedAsync();

        // Los mismos nombres, emails, números de orden y pagos existen en las dos empresas.
        foreach (var query in new[] { "?lastName=pérez", "?email=tienda", "?externalId=L-1", "?paymentReference=pay_luis_1", "?phone=300", "?q=gómez" })
        {
            var page = await ListAsync(mine.Api, query);
            Assert.All(page.Items, o => Assert.Contains(o.CustomerId, new[] { mine.Ana, mine.Luis }));
            Assert.DoesNotContain(page.Items, o => o.CustomerId == other.Ana || o.CustomerId == other.Luis);
        }
    }

    [Theory]
    [InlineData("?firstName=%20%20")]
    [InlineData("?phone=sin-digitos")]
    [InlineData("?externalId=%20")]
    public async Task InvalidFilters_Are400(string query)
    {
        var shop = await SeedAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await shop.Api.GetAsync("/api/orders" + query)).StatusCode);
    }

    [Fact]
    public async Task TooLongText_Is400()
    {
        var shop = await SeedAsync();

        var response = await shop.Api.GetAsync("/api/orders?lastName=" + new string('x', 101));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // Ana Gómez: A-1 (pending, día 1), A-2 (paid, día 2), A-3 (cancelled, día 3).
    // Luis Pérez: L-1 (pending, día 4, pay_luis_1), L-2 (paid, día 5, pay_luis_2).
    private async Task<Shop> SeedAsync()
    {
        var api = await factory.NewAccountClientAsync("Empresa con órdenes");
        var ana = await CreateCustomerAsync(api, new CreateCustomerRequest("ana@correo.com", "Ana", "Gómez", "+57 300-123-4567"));
        var luis = await CreateCustomerAsync(api, new CreateCustomerRequest("luis@tienda.com", "Luis", "Pérez", "301 555 0000"));

        await RegisterAsync(api, ana, "A-1", "pending", Day1, "pay_ana_1");
        await RegisterAsync(api, ana, "A-2", "paid", Day1.AddDays(1), "pay_ana_2");
        await RegisterAsync(api, ana, "A-3", "cancelled", Day1.AddDays(2), null);
        await RegisterAsync(api, luis, "L-1", "pending", Day1.AddDays(3), "pay_luis_1");
        await RegisterAsync(api, luis, "L-2", "paid", Day1.AddDays(4), "pay_luis_2");
        return new Shop(api, ana, luis);
    }

    private static async Task<long> CreateCustomerAsync(HttpClient api, CreateCustomerRequest request)
    {
        var response = await api.PostAsJsonAsync("/api/customers", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CustomerDetailResponse>())!.Id;
    }

    private static async Task RegisterAsync(HttpClient api, long customerId, string externalId, string status, DateTimeOffset placedAt, string? payment)
    {
        var request = new CreateOrderRequest(customerId, externalId, status, "USD", [new("SKU-1", "Producto", 10m, 1)],
            null, 0, 0, 0, 10m, payment, placedAt);
        Assert.Equal(HttpStatusCode.Created, (await api.PostAsJsonAsync("/api/orders", request)).StatusCode);
    }

    private static async Task<PagedResult<OrderSummaryResponse>> ListAsync(HttpClient api, string query)
    {
        var response = await api.GetAsync("/api/orders" + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PagedResult<OrderSummaryResponse>>())!;
    }

    private static async Task<List<string>> ExternalIdsAsync(HttpClient api, string query) =>
        (await ListAsync(api, query)).Items.Select(o => o.ExternalId).ToList();

    private static string Date(DateTimeOffset value) => Uri.EscapeDataString(value.ToString("O"));
}
