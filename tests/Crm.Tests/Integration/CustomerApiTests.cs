using System.Net;
using System.Net.Http.Json;
using Crm.Application;

namespace Crm.Tests;

[Collection(IntegrationCollection.Name)]
public class CustomerApiTests(CrmApiFactory factory)
{
    [Fact]
    public async Task Create_ThenGet_ReturnsNormalizedCustomer()
    {
        var api = await factory.NewAccountClientAsync();
        var email = TestApi.UniqueEmail("Ana");

        var response = await api.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(
            $"  {email.ToUpperInvariant()} ", "Ana", "Gómez", "+57 300", new() { ["utm_source"] = "instagram" }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<CustomerDetailResponse>())!;
        Assert.Equal($"/api/customers/{created.Id}", response.Headers.Location!.OriginalString);

        var fetched = (await api.GetFromJsonAsync<CustomerDetailResponse>($"/api/customers/{created.Id}"))!;
        Assert.Equal(email.ToLowerInvariant(), fetched.Email);
        Assert.Equal("active", fetched.Status);
        Assert.Equal("instagram", fetched.Tracking["utm_source"]);
    }

    [Fact]
    public async Task Create_WithDuplicateEmail_Returns409()
    {
        var api = await factory.NewAccountClientAsync();
        var email = TestApi.UniqueEmail();
        await CreateAsync(api, email);

        var response = await api.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(email.ToUpperInvariant()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(409, (await response.Content.ReadFromJsonAsync<ProblemBody>())!.Status);
    }

    [Theory]
    [InlineData("no-es-un-email")]
    [InlineData("")]
    public async Task Create_WithInvalidEmail_Returns400(string email)
    {
        var api = await factory.NewAccountClientAsync();

        var response = await api.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(email));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Create_WithTooManyTrackingKeys_Returns400()
    {
        var api = await factory.NewAccountClientAsync();
        var tracking = Enumerable.Range(1, 21).ToDictionary(i => $"k{i}", _ => "v");

        var response = await api.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(TestApi.UniqueEmail(), Tracking: tracking));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Update_ChangesProfile()
    {
        var api = await factory.NewAccountClientAsync();
        var created = await CreateAsync(api, TestApi.UniqueEmail());

        var response = await api.PutAsJsonAsync($"/api/customers/{created.Id}", new UpdateCustomerRequest("Ana María", "Gómez", "123"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<CustomerDetailResponse>())!;
        Assert.Equal("Ana María", updated.FirstName);
        Assert.Equal("123", updated.Phone);
    }

    [Fact]
    public async Task Delete_HidesCustomerAndFreesEmail()
    {
        var api = await factory.NewAccountClientAsync();
        var email = TestApi.UniqueEmail();
        var created = await CreateAsync(api, email);

        Assert.Equal(HttpStatusCode.NoContent, (await api.DeleteAsync($"/api/customers/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.GetAsync($"/api/customers/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.DeleteAsync($"/api/customers/{created.Id}")).StatusCode);

        var list = (await api.GetFromJsonAsync<PagedResult<CustomerSummaryResponse>>("/api/customers"))!;
        Assert.DoesNotContain(list.Items, c => c.Id == created.Id);

        var again = await CreateAsync(api, email);
        Assert.NotEqual(created.Id, again.Id);
    }

    [Fact]
    public async Task OtherAccount_CannotSeeOrTouchCustomer_ButCanUseSameEmail()
    {
        var owner = await factory.NewAccountClientAsync("Empresa A");
        var other = await factory.NewAccountClientAsync("Empresa B");
        var email = TestApi.UniqueEmail();
        var customer = await CreateAsync(owner, email);
        var address = new AddAddressRequest("shipping", "Calle 1", null, "Medellín", null, null, "CO");

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/customers/{customer.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await other.PutAsJsonAsync($"/api/customers/{customer.Id}", new UpdateCustomerRequest("X", null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await other.PostAsJsonAsync($"/api/customers/{customer.Id}/addresses", address)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/customers/{customer.Id}")).StatusCode);

        var otherList = (await other.GetFromJsonAsync<PagedResult<CustomerSummaryResponse>>("/api/customers"))!;
        Assert.DoesNotContain(otherList.Items, c => c.Id == customer.Id);

        var sameEmailInOther = await CreateAsync(other, email);
        Assert.NotEqual(customer.Id, sameEmailInOther.Id);

        // El dueño sigue viendo su cliente intacto.
        var stillThere = (await owner.GetFromJsonAsync<CustomerDetailResponse>($"/api/customers/{customer.Id}"))!;
        Assert.Null(stillThere.FirstName);
        Assert.Empty(stillThere.Addresses);
    }

    [Fact]
    public async Task List_IsPaginatedAndCapsPageSizeAt100()
    {
        var api = await factory.NewAccountClientAsync();
        for (var i = 0; i < 3; i++)
            await CreateAsync(api, TestApi.UniqueEmail($"c{i}"));

        var firstPage = (await api.GetFromJsonAsync<PagedResult<CustomerSummaryResponse>>("/api/customers?page=1&pageSize=2"))!;
        var secondPage = (await api.GetFromJsonAsync<PagedResult<CustomerSummaryResponse>>("/api/customers?page=2&pageSize=2"))!;
        var capped = (await api.GetFromJsonAsync<PagedResult<CustomerSummaryResponse>>("/api/customers?pageSize=500"))!;

        Assert.Equal(3, firstPage.Total);
        Assert.Equal(2, firstPage.Items.Count);
        Assert.Single(secondPage.Items);
        Assert.Empty(firstPage.Items.Select(c => c.Id).Intersect(secondPage.Items.Select(c => c.Id)));
        Assert.Equal(100, capped.PageSize);
    }

    [Fact]
    public async Task AddAddress_KeepsOneDefaultPerType()
    {
        var api = await factory.NewAccountClientAsync();
        var customer = await CreateAsync(api, TestApi.UniqueEmail());
        var url = $"/api/customers/{customer.Id}/addresses";

        await api.PostAsJsonAsync(url, new AddAddressRequest("shipping", "Calle 1", null, "Medellín", null, null, "co", true));
        var second = await api.PostAsJsonAsync(url, new AddAddressRequest("SHIPPING", "Calle 2", null, "Bogotá", null, null, "CO", true));
        var badType = await api.PostAsJsonAsync(url, new AddAddressRequest("casa", "Calle 3", null, "Cali", null, null, "CO"));

        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badType.StatusCode);
        var detail = (await api.GetFromJsonAsync<CustomerDetailResponse>($"/api/customers/{customer.Id}"))!;
        Assert.Equal(2, detail.Addresses.Count);
        Assert.Equal("Calle 2", Assert.Single(detail.Addresses, a => a.IsDefault).Line1);
        Assert.All(detail.Addresses, a => Assert.Equal("CO", a.Country));
    }

    private static async Task<CustomerDetailResponse> CreateAsync(HttpClient api, string email)
    {
        var response = await api.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(email));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CustomerDetailResponse>())!;
    }
}
