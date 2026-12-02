using System.Net;
using System.Net.Http.Json;
using Crm.Application;
using Npgsql;

namespace Crm.Tests;

[Collection(IntegrationCollection.Name)]
public class CustomerSearchTests(CrmApiFactory factory)
{
    [Fact]
    public async Task Text_FindsByEmailOrNameIgnoringCase()
    {
        var (api, c) = await SeedAsync();

        Assert.Equal([c.Ana], await SearchIdsAsync(api, "?text=GÓMEZ"));
        Assert.Equal([c.Luis], await SearchIdsAsync(api, "?text=empresa.com"));
    }

    [Fact]
    public async Task Status_FiltersAndRejectsUnknownStatus()
    {
        var (api, c) = await SeedAsync();
        await SqlAsync("UPDATE customers SET status = 'blocked' WHERE id = @id", c.Luis);

        Assert.Equal([c.Luis], await SearchIdsAsync(api, "?status=blocked"));
        Assert.Equal(HttpStatusCode.BadRequest, (await api.GetAsync("/api/customers?status=dormido")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await api.GetAsync("/api/customers?status=1")).StatusCode);
    }

    [Fact]
    public async Task Tag_FiltersByTagNameIgnoringCase()
    {
        var (api, c) = await SeedAsync();
        await TagAsync(c.Ana, "vip");

        Assert.Equal([c.Ana], await SearchIdsAsync(api, "?tag=VIP"));
        Assert.Empty(await SearchIdsAsync(api, "?tag=mayorista"));
    }

    [Fact]
    public async Task Tracking_FiltersByExactKeyAndValue()
    {
        var (api, c) = await SeedAsync();

        Assert.Equal([c.Ana], await SearchIdsAsync(api, "?trackingKey=utm_source&trackingValue=instagram"));
        Assert.Equal([c.Luis], await SearchIdsAsync(api, "?trackingKey=utm_source&trackingValue=google"));
        Assert.Empty(await SearchIdsAsync(api, "?trackingKey=utm_source&trackingValue=insta"));
    }

    [Theory]
    [InlineData("?trackingKey=utm_source")]
    [InlineData("?trackingValue=instagram")]
    public async Task Tracking_RequiresKeyAndValueTogether(string query)
    {
        var (api, _) = await SeedAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await api.GetAsync($"/api/customers{query}")).StatusCode);
    }

    [Fact]
    public async Task Filters_CombineWithAnd()
    {
        var (api, c) = await SeedAsync();
        await TagAsync(c.Ana, "vip");
        await TagAsync(c.Luis, "vip");

        Assert.Equal([c.Luis], await SearchIdsAsync(api, "?tag=vip&trackingKey=utm_source&trackingValue=google"));
        Assert.Equal([c.Ana], await SearchIdsAsync(api, "?tag=vip&text=ana&status=active"));
        Assert.Empty(await SearchIdsAsync(api, "?tag=vip&text=ana&status=blocked"));
    }

    [Fact]
    public async Task Search_NeverReturnsOtherAccountCustomers()
    {
        var (_, c) = await SeedAsync();
        var (other, _) = await SeedAsync();

        var ids = await SearchIdsAsync(other, "?trackingKey=utm_source&trackingValue=instagram");

        Assert.DoesNotContain(c.Ana, ids);
        Assert.Single(ids);
    }

    [Fact]
    public async Task ReplaceTracking_ReplacesEverythingAndRecordsEventOnlyOnChange()
    {
        var (api, c) = await SeedAsync();
        var url = $"/api/customers/{c.Ana}/tracking";

        var replaced = await api.PutAsJsonAsync(url, new ReplaceTrackingRequest(new() { ["gclid"] = "abc" }));
        await api.PutAsJsonAsync(url, new ReplaceTrackingRequest(new() { ["gclid"] = "abc" }));

        var detail = (await replaced.Content.ReadFromJsonAsync<CustomerDetailResponse>())!;
        Assert.Equal(new Dictionary<string, string> { ["gclid"] = "abc" }, detail.Tracking);
        Assert.Empty(await SearchIdsAsync(api, "?trackingKey=utm_source&trackingValue=instagram"));

        var timeline = (await api.GetFromJsonAsync<PagedResult<TimelineItemResponse>>($"/api/customers/{c.Ana}/timeline"))!;
        Assert.Single(timeline.Items, i => i.Type == "customer.tracking_updated");
    }

    [Fact]
    public async Task ReplaceTracking_With21Keys_Returns400()
    {
        var (api, c) = await SeedAsync();
        var tracking = Enumerable.Range(1, 21).ToDictionary(i => $"k{i}", _ => "v");

        var response = await api.PutAsJsonAsync($"/api/customers/{c.Ana}/tracking", new ReplaceTrackingRequest(tracking));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private sealed record Seeded(long Ana, long Luis);

    // Cada prueba usa su propia empresa: los filtros se comprueban con igualdad exacta
    // sin que interfieran los clientes de otras pruebas.
    private async Task<(HttpClient Api, Seeded Customers)> SeedAsync()
    {
        var api = await factory.NewAccountClientAsync();
        var ana = await CreateAsync(api, new CreateCustomerRequest(
            TestApi.UniqueEmail("ana"), "Ana", "Gómez", null, new() { ["utm_source"] = "instagram", ["utm_campaign"] = "navidad" }));
        var luis = await CreateAsync(api, new CreateCustomerRequest(
            $"luis-{Guid.NewGuid():N}@empresa.com", "Luis", "Pérez", null, new() { ["utm_source"] = "google" }));
        return (api, new Seeded(ana, luis));
    }

    private static async Task<long> CreateAsync(HttpClient api, CreateCustomerRequest request)
    {
        var response = await api.PostAsJsonAsync("/api/customers", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CustomerDetailResponse>())!.Id;
    }

    private static async Task<long[]> SearchIdsAsync(HttpClient api, string query)
    {
        var response = await api.GetAsync($"/api/customers{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = (await response.Content.ReadFromJsonAsync<PagedResult<CustomerSummaryResponse>>())!;
        return page.Items.Select(i => i.Id).Order().ToArray();
    }

    // Las rutas de etiquetas llegan en el paso 5; hasta entonces se insertan por SQL.
    private Task TagAsync(long customerId, string tag) => SqlAsync(
        """
        INSERT INTO tags (account_id, name)
        SELECT account_id, @name FROM customers WHERE id = @id
        ON CONFLICT (account_id, name) DO NOTHING;
        INSERT INTO customer_tags (customer_id, tag_id)
        SELECT c.id, t.id FROM customers c JOIN tags t ON t.account_id = c.account_id AND t.name = @name
        WHERE c.id = @id;
        """, customerId, tag);

    private async Task SqlAsync(string sql, long id, string? name = null)
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", id);
        if (name is not null)
            command.Parameters.AddWithValue("name", name);
        await command.ExecuteNonQueryAsync();
    }
}
