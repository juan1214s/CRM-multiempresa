using System.Net;
using System.Net.Http.Json;
using Crm.Application;

namespace Crm.Tests;

// Filtros de GET /api/customers agregados con los de órdenes: búsqueda rápida, campos sueltos,
// consentimiento, fechas de alta, modificación y última compra, y rango de gasto.
// Cada prueba arma su propia empresa con tres clientes:
//   Ana Gómez: acepta marketing, teléfono +57 300-123-4567, dos órdenes pagadas de 100 (días 1 y 11).
//   Luis Pérez: no acepta marketing, una orden pagada de 500 (día 6).
//   Marta Ruiz: sin órdenes.
[Collection(IntegrationCollection.Name)]
public class CustomerFilterTests(CrmApiFactory factory)
{
    private static readonly DateTimeOffset Day1 = DateTimeOffset.Parse("2026-11-01T10:00:00Z");

    private sealed record Shop(HttpClient Api, long Ana, long Luis, long Marta);

    [Fact]
    public async Task QuickSearch_ByIdEmailOrLastName()
    {
        var shop = await SeedAsync();

        Assert.Equal([shop.Luis], await IdsAsync(shop.Api, $"?q={shop.Luis}"));
        Assert.Equal([shop.Luis], await IdsAsync(shop.Api, "?q=" + Uri.EscapeDataString("@EMPRESA.com")));
        Assert.Equal([shop.Ana], await IdsAsync(shop.Api, "?q=" + Uri.EscapeDataString("GÓMEZ")));
        // Sin "@", el texto busca solo en el apellido: "ana" es un nombre y no encuentra nada.
        Assert.Empty(await IdsAsync(shop.Api, "?q=ana"));
    }

    [Fact]
    public async Task SingleFields_ArePartialAndCaseInsensitive()
    {
        var shop = await SeedAsync();

        Assert.Equal([shop.Marta], await IdsAsync(shop.Api, "?firstName=MAR"));
        Assert.Equal([shop.Luis], await IdsAsync(shop.Api, "?lastName=pérez"));
        Assert.Equal([shop.Luis], await IdsAsync(shop.Api, "?email=" + Uri.EscapeDataString("@empresa")));
        Assert.Equal([shop.Ana], await IdsAsync(shop.Api, "?phone=" + Uri.EscapeDataString("(300) 123")));
    }

    [Fact]
    public async Task MarketingConsent_TrueOrFalse()
    {
        var shop = await SeedAsync();

        Assert.Equal([shop.Ana], await IdsAsync(shop.Api, "?marketingConsent=true"));
        Assert.Equal([shop.Luis, shop.Marta], await IdsAsync(shop.Api, "?marketingConsent=false"));
        Assert.Equal(HttpStatusCode.BadRequest, (await shop.Api.GetAsync("/api/customers?marketingConsent=quizas")).StatusCode);
    }

    [Fact]
    public async Task CreatedAndUpdatedRanges_IncludeFromAndExcludeTo()
    {
        var api = await factory.NewAccountClientAsync("Empresa con fechas");
        var first = await CreateAsync(api, "primero");
        var between = DateTimeOffset.UtcNow;
        await Task.Delay(50);
        var second = await CreateAsync(api, "segundo");

        Assert.Equal([first], await IdsAsync(api, $"?createdTo={Date(between)}"));
        Assert.Equal([second], await IdsAsync(api, $"?createdFrom={Date(between)}"));

        // Cambiar el perfil del primero lo vuelve "modificado" después de ese momento.
        var touched = DateTimeOffset.UtcNow;
        await Task.Delay(50);
        Assert.Equal(HttpStatusCode.OK,
            (await api.PutAsJsonAsync($"/api/customers/{first}", new UpdateCustomerRequest("Primero", null, null))).StatusCode);
        Assert.Equal([first], await IdsAsync(api, $"?updatedFrom={Date(touched)}"));
    }

    [Fact]
    public async Task LastOrderRange_UsesTheMostRecentOrder_AndLeavesOutCustomersWithoutOrders()
    {
        var shop = await SeedAsync();

        // La última compra de Ana es el día 11 y la de Luis el día 6.
        Assert.Equal([shop.Ana], await IdsAsync(shop.Api, $"?lastOrderFrom={Date(Day1.AddDays(7))}"));
        Assert.Equal([shop.Luis], await IdsAsync(shop.Api, $"?lastOrderTo={Date(Day1.AddDays(7))}"));
        Assert.Equal([shop.Ana, shop.Luis], await IdsAsync(shop.Api, $"?lastOrderFrom={Date(Day1)}"));
    }

    [Fact]
    public async Task SpentRange_IncludesBothEnds_AndCustomersWithoutPurchasesSpentZero()
    {
        var shop = await SeedAsync();

        Assert.Equal([shop.Ana, shop.Marta], await IdsAsync(shop.Api, "?maxSpent=200"));
        Assert.Equal([shop.Ana], await IdsAsync(shop.Api, "?minSpent=200&maxSpent=200"));
        Assert.Equal([shop.Luis], await IdsAsync(shop.Api, "?minSpent=201"));
    }

    [Fact]
    public async Task Filters_CombineWithAnd()
    {
        var shop = await SeedAsync();

        Assert.Equal([shop.Ana], await IdsAsync(shop.Api, $"?marketingConsent=true&maxSpent=300&lastOrderFrom={Date(Day1)}"));
        Assert.Empty(await IdsAsync(shop.Api, "?marketingConsent=true&lastName=pérez"));
    }

    [Fact]
    public async Task Filters_NeverReturnCustomersFromAnotherAccount()
    {
        var mine = await SeedAsync();
        var other = await SeedAsync();

        foreach (var query in new[] { "?lastName=gómez", "?phone=300", "?marketingConsent=false", "?maxSpent=1000", $"?lastOrderFrom={Date(Day1)}", $"?q={other.Ana}" })
        {
            var ids = await IdsAsync(mine.Api, query);
            Assert.All(ids, id => Assert.Contains(id, new[] { mine.Ana, mine.Luis, mine.Marta }));
        }
    }

    [Theory]
    [InlineData("?minSpent=300&maxSpent=100")]
    [InlineData("?maxSpent=-1")]
    [InlineData("?phone=sin-digitos")]
    [InlineData("?firstName=%20")]
    [InlineData("?lastOrderFrom=2026-11-05T00:00:00Z&lastOrderTo=2026-11-01T00:00:00Z")]
    [InlineData("?createdFrom=2026-11-01T00:00:00Z&createdTo=2026-11-01T00:00:00Z")]
    public async Task InvalidFilters_Are400(string query)
    {
        var shop = await SeedAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await shop.Api.GetAsync("/api/customers" + query)).StatusCode);
    }

    [Fact]
    public async Task Text_LongerThan100Characters_Is400()
    {
        var shop = await SeedAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await shop.Api.GetAsync("/api/customers?text=" + new string('x', 101))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await shop.Api.GetAsync("/api/customers?text=" + new string('x', 100))).StatusCode);
    }

    private async Task<Shop> SeedAsync()
    {
        var api = await factory.NewAccountClientAsync("Empresa con clientes");
        var ana = await CreateAsync(api, new CreateCustomerRequest(TestApi.UniqueEmail("ana"), "Ana", "Gómez", "+57 300-123-4567"));
        var luis = await CreateAsync(api, new CreateCustomerRequest($"luis-{Guid.NewGuid():N}@empresa.com", "Luis", "Pérez", "301 555 0000"));
        var marta = await CreateAsync(api, new CreateCustomerRequest(TestApi.UniqueEmail("marta"), "Marta", "Ruiz"));

        Assert.Equal(HttpStatusCode.OK,
            (await api.PutAsJsonAsync($"/api/customers/{ana}/consent", new SetConsentRequest(true))).StatusCode);
        await OrderAsync(api, ana, "A-1", 100m, Day1);
        await OrderAsync(api, ana, "A-2", 100m, Day1.AddDays(10));
        await OrderAsync(api, luis, "L-1", 500m, Day1.AddDays(5));
        return new Shop(api, ana, luis, marta);
    }

    private static Task<long> CreateAsync(HttpClient api, string name) =>
        CreateAsync(api, new CreateCustomerRequest(TestApi.UniqueEmail(name), name));

    private static async Task<long> CreateAsync(HttpClient api, CreateCustomerRequest request)
    {
        var response = await api.PostAsJsonAsync("/api/customers", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CustomerDetailResponse>())!.Id;
    }

    private static async Task OrderAsync(HttpClient api, long customerId, string externalId, decimal total, DateTimeOffset placedAt)
    {
        var request = new CreateOrderRequest(customerId, externalId, "paid", "USD", [new("SKU-1", "Producto", total, 1)],
            null, 0, 0, 0, total, null, placedAt);
        Assert.Equal(HttpStatusCode.Created, (await api.PostAsJsonAsync("/api/orders", request)).StatusCode);
    }

    private static async Task<long[]> IdsAsync(HttpClient api, string query)
    {
        var response = await api.GetAsync("/api/customers" + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = (await response.Content.ReadFromJsonAsync<PagedResult<CustomerSummaryResponse>>())!;
        return page.Items.Select(i => i.Id).Order().ToArray();
    }

    private static string Date(DateTimeOffset value) => Uri.EscapeDataString(value.ToString("O"));
}
