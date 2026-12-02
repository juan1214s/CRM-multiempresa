using System.Net;
using System.Net.Http.Json;
using Crm.Application;

namespace Crm.Tests;

[Collection(IntegrationCollection.Name)]
public class TaskApiTests(CrmApiFactory factory)
{
    [Fact]
    public async Task Create_ReturnsOpenTaskAndAppearsInCustomerTimeline()
    {
        var api = await factory.NewAccountClientAsync();
        var customerId = await CreateCustomerAsync(api);

        var response = await api.PostAsJsonAsync("/api/tasks",
            new CreateTaskRequest(customerId, "Llamar", DateTimeOffset.Parse("2026-12-10T10:00:00-05:00"), "laura"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var task = (await response.Content.ReadFromJsonAsync<TaskResponse>())!;
        Assert.Equal("open", task.Status);
        Assert.Equal(DateTimeOffset.Parse("2026-12-10T15:00:00Z"), task.DueAt);
        Assert.Contains("task.created", await EventTypesAsync(api, customerId));
    }

    [Fact]
    public async Task Create_ForMissingCustomer_Returns404()
    {
        var api = await factory.NewAccountClientAsync();

        var response = await api.PostAsJsonAsync("/api/tasks", new CreateTaskRequest(999_999_999, "Llamar"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Create_ForDeletedCustomer_Returns404()
    {
        var api = await factory.NewAccountClientAsync();
        var customerId = await CreateCustomerAsync(api);
        await api.DeleteAsync($"/api/customers/{customerId}");

        var response = await api.PostAsJsonAsync("/api/tasks", new CreateTaskRequest(customerId, "Llamar"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Create_WithEmptyTitle_Returns400()
    {
        var api = await factory.NewAccountClientAsync();
        var customerId = await CreateCustomerAsync(api);

        var response = await api.PostAsJsonAsync("/api/tasks", new CreateTaskRequest(customerId, " "));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Complete_WorksOnceThenReturns400()
    {
        var api = await factory.NewAccountClientAsync();
        var customerId = await CreateCustomerAsync(api);
        var task = await CreateTaskAsync(api, customerId, "Llamar");

        var first = await api.PostAsync($"/api/tasks/{task.Id}/complete", null);
        var second = await api.PostAsync($"/api/tasks/{task.Id}/complete", null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var done = (await first.Content.ReadFromJsonAsync<TaskResponse>())!;
        Assert.Equal("done", done.Status);
        Assert.NotNull(done.CompletedAt);
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.Single(await EventTypesAsync(api, customerId), t => t == "task.completed");
    }

    [Fact]
    public async Task List_FiltersByCustomerAndStatus_AndOrdersByDueDate()
    {
        var api = await factory.NewAccountClientAsync();
        var ana = await CreateCustomerAsync(api);
        var luis = await CreateCustomerAsync(api);
        var noDate = await CreateTaskAsync(api, ana, "Sin fecha");
        var late = await CreateTaskAsync(api, ana, "Tarde", DateTimeOffset.Parse("2026-12-20T00:00:00Z"));
        var soon = await CreateTaskAsync(api, ana, "Pronto", DateTimeOffset.Parse("2026-12-05T00:00:00Z"));
        var other = await CreateTaskAsync(api, luis, "De Luis");
        await api.PostAsync($"/api/tasks/{late.Id}/complete", null);

        Assert.Equal([soon.Id, late.Id, noDate.Id], await ListIdsAsync(api, $"?customerId={ana}"));
        Assert.Equal([soon.Id, noDate.Id], await ListIdsAsync(api, $"?customerId={ana}&status=open"));
        Assert.Equal([late.Id], await ListIdsAsync(api, "?status=DONE"));
        Assert.Equal([soon.Id, noDate.Id, other.Id], await ListIdsAsync(api, "?status=open"));
        Assert.Equal(HttpStatusCode.BadRequest, (await api.GetAsync("/api/tasks?status=pending")).StatusCode);
    }

    [Fact]
    public async Task OtherAccount_CannotCreateForCustomer_ListOrCompleteTasks()
    {
        var owner = await factory.NewAccountClientAsync("Empresa A");
        var other = await factory.NewAccountClientAsync("Empresa B");
        var customerId = await CreateCustomerAsync(owner);
        var task = await CreateTaskAsync(owner, customerId, "Llamar");

        Assert.Equal(HttpStatusCode.NotFound,
            (await other.PostAsJsonAsync("/api/tasks", new CreateTaskRequest(customerId, "Intruso"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"/api/tasks/{task.Id}/complete", null)).StatusCode);
        Assert.Empty(await ListIdsAsync(other, ""));
        Assert.Equal([task.Id], await ListIdsAsync(owner, "?status=open"));
    }

    private static async Task<long> CreateCustomerAsync(HttpClient api)
    {
        var response = await api.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(TestApi.UniqueEmail()));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CustomerDetailResponse>())!.Id;
    }

    private static async Task<TaskResponse> CreateTaskAsync(HttpClient api, long customerId, string title, DateTimeOffset? dueAt = null)
    {
        var response = await api.PostAsJsonAsync("/api/tasks", new CreateTaskRequest(customerId, title, dueAt));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TaskResponse>())!;
    }

    private static async Task<long[]> ListIdsAsync(HttpClient api, string query) =>
        (await api.GetFromJsonAsync<PagedResult<TaskResponse>>($"/api/tasks{query}"))!.Items.Select(t => t.Id).ToArray();

    private static async Task<string[]> EventTypesAsync(HttpClient api, long customerId) =>
        (await api.GetFromJsonAsync<PagedResult<TimelineItemResponse>>($"/api/customers/{customerId}/timeline?pageSize=100"))!
            .Items.Select(i => i.Type).ToArray();
}
