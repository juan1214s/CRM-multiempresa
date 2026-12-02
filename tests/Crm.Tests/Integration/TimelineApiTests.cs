using System.Net;
using System.Net.Http.Json;
using Crm.Application;

namespace Crm.Tests;

[Collection(IntegrationCollection.Name)]
public class TimelineApiTests(CrmApiFactory factory)
{
    [Fact]
    public async Task CreatingCustomer_LeavesCustomerCreatedWithCamelCaseData()
    {
        var api = await factory.NewAccountClientAsync();
        var customer = await CreateCustomerAsync(api, "Ana");

        var timeline = await GetTimelineAsync(api, customer.Id);

        var created = Assert.Single(timeline.Items);
        Assert.Equal("customer.created", created.Type);
        Assert.Equal(customer.Email, created.Data.GetProperty("email").GetString());
        Assert.Equal("Ana", created.Data.GetProperty("firstName").GetString());
        Assert.Equal(TimeSpan.Zero, created.CreatedAt.Offset);
    }

    [Fact]
    public async Task Timeline_IsOrderedNewestFirst()
    {
        var api = await factory.NewAccountClientAsync();
        var customer = await CreateCustomerAsync(api, "Ana");
        await api.PutAsJsonAsync($"/api/customers/{customer.Id}", new UpdateCustomerRequest("Ana María", null, null));
        await api.PostAsJsonAsync($"/api/customers/{customer.Id}/addresses",
            new AddAddressRequest("billing", "Calle 1", null, "Cali", null, null, "CO"));

        var timeline = await GetTimelineAsync(api, customer.Id);

        Assert.Equal(["customer.address_added", "customer.updated", "customer.created"], timeline.Items.Select(i => i.Type));
        Assert.Equal(3, timeline.Total);
    }

    [Fact]
    public async Task UpdateWithoutChanges_DoesNotAddEvent()
    {
        var api = await factory.NewAccountClientAsync();
        var customer = await CreateCustomerAsync(api, "Ana");

        await api.PutAsJsonAsync($"/api/customers/{customer.Id}", new UpdateCustomerRequest("Ana", null, null));

        Assert.Single((await GetTimelineAsync(api, customer.Id)).Items);
    }

    [Fact]
    public async Task Timeline_IsPaginated()
    {
        var api = await factory.NewAccountClientAsync();
        var customer = await CreateCustomerAsync(api, "Ana");
        for (var i = 0; i < 3; i++)
            await api.PutAsJsonAsync($"/api/customers/{customer.Id}", new UpdateCustomerRequest($"Ana {i}", null, null));

        var page = await GetTimelineAsync(api, customer.Id, "?page=2&pageSize=3");

        Assert.Equal(4, page.Total);
        Assert.Equal("customer.created", Assert.Single(page.Items).Type);
    }

    [Fact]
    public async Task OtherAccount_GetsNotFound()
    {
        var owner = await factory.NewAccountClientAsync("Empresa A");
        var other = await factory.NewAccountClientAsync("Empresa B");
        var customer = await CreateCustomerAsync(owner, "Ana");

        var response = await other.GetAsync($"/api/customers/{customer.Id}/timeline");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static async Task<CustomerDetailResponse> CreateCustomerAsync(HttpClient api, string firstName)
    {
        var response = await api.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(TestApi.UniqueEmail(), firstName));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CustomerDetailResponse>())!;
    }

    private static async Task<PagedResult<TimelineItemResponse>> GetTimelineAsync(HttpClient api, long customerId, string query = "") =>
        (await api.GetFromJsonAsync<PagedResult<TimelineItemResponse>>($"/api/customers/{customerId}/timeline{query}"))!;
}
