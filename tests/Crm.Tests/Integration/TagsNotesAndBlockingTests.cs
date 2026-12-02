using System.Net;
using System.Net.Http.Json;
using Crm.Application;

namespace Crm.Tests;

[Collection(IntegrationCollection.Name)]
public class TagsNotesAndBlockingTests(CrmApiFactory factory)
{
    [Fact]
    public async Task AddTagTwice_DoesNotDuplicateNorRecordSecondEvent()
    {
        var api = await factory.NewAccountClientAsync();
        var id = await CreateCustomerAsync(api);

        var first = await api.PostAsJsonAsync($"/api/customers/{id}/tags", new AddTagRequest("VIP"));
        var second = await api.PostAsJsonAsync($"/api/customers/{id}/tags", new AddTagRequest(" vip "));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(["vip"], (await second.Content.ReadFromJsonAsync<string[]>())!);
        Assert.Equal(["vip"], (await GetCustomerAsync(api, id)).Tags);
        Assert.Single(await EventTypesAsync(api, id), t => t == "customer.tag_added");
        Assert.Single((await api.GetFromJsonAsync<TagResponse[]>("/api/tags"))!);
    }

    [Fact]
    public async Task SameTagOnTwoCustomers_ReusesTheAccountTag()
    {
        var api = await factory.NewAccountClientAsync();
        var ana = await CreateCustomerAsync(api);
        var luis = await CreateCustomerAsync(api);

        await api.PostAsJsonAsync($"/api/customers/{ana}/tags", new AddTagRequest("vip"));
        await api.PostAsJsonAsync($"/api/customers/{luis}/tags", new AddTagRequest("vip"));
        await api.PostAsJsonAsync($"/api/customers/{luis}/tags", new AddTagRequest("mayorista"));

        var tags = (await api.GetFromJsonAsync<TagResponse[]>("/api/tags"))!;
        Assert.Equal(["mayorista", "vip"], tags.Select(t => t.Name));
        Assert.Equal(["mayorista", "vip"], (await GetCustomerAsync(api, luis)).Tags);
    }

    [Fact]
    public async Task RemoveTag_WorksAndIsIdempotent()
    {
        var api = await factory.NewAccountClientAsync();
        var id = await CreateCustomerAsync(api);
        await api.PostAsJsonAsync($"/api/customers/{id}/tags", new AddTagRequest("vip"));

        var removed = await api.DeleteAsync($"/api/customers/{id}/tags/VIP");
        var again = await api.DeleteAsync($"/api/customers/{id}/tags/vip");

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        Assert.Empty((await GetCustomerAsync(api, id)).Tags);
        Assert.Single(await EventTypesAsync(api, id), t => t == "customer.tag_removed");
        Assert.Single((await api.GetFromJsonAsync<TagResponse[]>("/api/tags"))!);
    }

    [Fact]
    public async Task AddTag_WithInvalidName_Returns400()
    {
        var api = await factory.NewAccountClientAsync();
        var id = await CreateCustomerAsync(api);

        var response = await api.PostAsJsonAsync($"/api/customers/{id}/tags", new AddTagRequest(new string('x', 61)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task EachNote_AppearsInDetailAndTimeline()
    {
        var api = await factory.NewAccountClientAsync();
        var id = await CreateCustomerAsync(api);

        var created = await api.PostAsJsonAsync($"/api/customers/{id}/notes", new AddNoteRequest("Primera", "laura"));
        await api.PostAsJsonAsync($"/api/customers/{id}/notes", new AddNoteRequest("Segunda"));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("laura", (await created.Content.ReadFromJsonAsync<NoteResponse>())!.Author);
        Assert.Equal(["Segunda", "Primera"], (await GetCustomerAsync(api, id)).Notes.Select(n => n.Body));
        Assert.Equal(2, (await EventTypesAsync(api, id)).Count(t => t == "customer.note_added"));
    }

    [Fact]
    public async Task AddNote_WithEmptyBody_Returns400()
    {
        var api = await factory.NewAccountClientAsync();
        var id = await CreateCustomerAsync(api);

        var response = await api.PostAsJsonAsync($"/api/customers/{id}/notes", new AddNoteRequest("  "));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task BlockAndUnblock_ChangeStatusAndRecordOnlyRealChanges()
    {
        var api = await factory.NewAccountClientAsync();
        var id = await CreateCustomerAsync(api);

        await api.PostAsync($"/api/customers/{id}/block", null);
        var blockedAgain = await api.PostAsync($"/api/customers/{id}/block", null);
        Assert.Equal("blocked", (await blockedAgain.Content.ReadFromJsonAsync<CustomerDetailResponse>())!.Status);

        await api.PostAsync($"/api/customers/{id}/unblock", null);
        Assert.Equal("active", (await GetCustomerAsync(api, id)).Status);

        var types = await EventTypesAsync(api, id);
        Assert.Single(types, t => t == "customer.blocked");
        Assert.Single(types, t => t == "customer.unblocked");
    }

    [Fact]
    public async Task OtherAccount_CannotTagNoteOrBlock_AndDoesNotSeeTags()
    {
        var owner = await factory.NewAccountClientAsync("Empresa A");
        var other = await factory.NewAccountClientAsync("Empresa B");
        var id = await CreateCustomerAsync(owner);
        await owner.PostAsJsonAsync($"/api/customers/{id}/tags", new AddTagRequest("vip"));

        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"/api/customers/{id}/tags", new AddTagRequest("x"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/customers/{id}/tags/vip")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync($"/api/customers/{id}/notes", new AddNoteRequest("x"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"/api/customers/{id}/block", null)).StatusCode);
        Assert.Empty((await other.GetFromJsonAsync<TagResponse[]>("/api/tags"))!);

        var detail = await GetCustomerAsync(owner, id);
        Assert.Equal(["vip"], detail.Tags);
        Assert.Equal("active", detail.Status);
        Assert.Empty(detail.Notes);
    }

    private static async Task<long> CreateCustomerAsync(HttpClient api)
    {
        var response = await api.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(TestApi.UniqueEmail()));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CustomerDetailResponse>())!.Id;
    }

    private static async Task<CustomerDetailResponse> GetCustomerAsync(HttpClient api, long id) =>
        (await api.GetFromJsonAsync<CustomerDetailResponse>($"/api/customers/{id}"))!;

    private static async Task<string[]> EventTypesAsync(HttpClient api, long id) =>
        (await api.GetFromJsonAsync<PagedResult<TimelineItemResponse>>($"/api/customers/{id}/timeline?pageSize=100"))!
            .Items.Select(i => i.Type).ToArray();
}
