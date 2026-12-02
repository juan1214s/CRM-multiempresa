using System.Net;
using System.Net.Http.Json;
using Crm.Application;
using Crm.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Crm.Tests;

[Collection(IntegrationCollection.Name)]
public class WebhookApiTests(CrmApiFactory factory)
{
    private const string Url = "https://tienda.ejemplo.com/hooks";

    [Fact]
    public async Task SecretAppearsOnlyWhenCreating()
    {
        var api = await factory.NewAccountClientAsync();

        var created = await SubscribeAsync(api, "*");
        var listJson = await api.GetStringAsync("/api/webhooks/subscriptions");

        Assert.StartsWith("whsec_", created.Secret);
        Assert.DoesNotContain(created.Secret, listJson);
        Assert.DoesNotContain("secret", listJson, StringComparison.OrdinalIgnoreCase);
        var listed = Assert.Single((await api.GetFromJsonAsync<SubscriptionResponse[]>("/api/webhooks/subscriptions"))!);
        Assert.True(listed.Active);
    }

    [Fact]
    public async Task Events_CreatePendingDeliveriesOnlyForSameAccountSubscriptions()
    {
        var a = await factory.NewAccountClientAsync("Empresa A");
        var b = await factory.NewAccountClientAsync("Empresa B");
        var subA = await SubscribeAsync(a, "*");
        await SubscribeAsync(b, "*");

        await CreateCustomerAsync(a);

        var deliveriesA = await DeliveriesAsync(a);
        var delivery = Assert.Single(deliveriesA);
        Assert.Equal("customer.created", delivery.EventType);
        Assert.Equal(subA.Id, delivery.SubscriptionId);
        Assert.Equal("pending", delivery.Status);
        Assert.Equal(0, delivery.Attempt);
        Assert.Empty(await DeliveriesAsync(b));
    }

    [Fact]
    public async Task OnlyMatchingEventTypesCreateDeliveries()
    {
        var api = await factory.NewAccountClientAsync();
        await SubscribeAsync(api, "customer.tag_added");
        var customerId = await CreateCustomerAsync(api);

        await api.PostAsJsonAsync($"/api/customers/{customerId}/tags", new AddTagRequest("vip"));

        Assert.Equal(["customer.tag_added"], (await DeliveriesAsync(api)).Select(d => d.EventType));
    }

    [Fact]
    public async Task OneEventWithTwoSubscriptions_CreatesTwoDeliveries()
    {
        var api = await factory.NewAccountClientAsync();
        await SubscribeAsync(api, "*");
        await SubscribeAsync(api, "customer.created");

        await CreateCustomerAsync(api);

        Assert.Equal(2, (await DeliveriesAsync(api)).Count);
    }

    [Fact]
    public async Task DeactivatedSubscription_ReceivesNothing()
    {
        var api = await factory.NewAccountClientAsync();
        var subscription = await SubscribeAsync(api, "*");

        var deactivated = await api.DeleteAsync($"/api/webhooks/subscriptions/{subscription.Id}");
        await CreateCustomerAsync(api);

        Assert.Equal(HttpStatusCode.NoContent, deactivated.StatusCode);
        Assert.Empty(await DeliveriesAsync(api));
        Assert.False(Assert.Single((await api.GetFromJsonAsync<SubscriptionResponse[]>("/api/webhooks/subscriptions"))!).Active);
    }

    [Fact]
    public async Task OtherAccount_CannotSeeOrDeactivateSubscriptions()
    {
        var owner = await factory.NewAccountClientAsync("Empresa A");
        var other = await factory.NewAccountClientAsync("Empresa B");
        var subscription = await SubscribeAsync(owner, "*");

        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/api/webhooks/subscriptions/{subscription.Id}")).StatusCode);
        Assert.Empty((await other.GetFromJsonAsync<SubscriptionResponse[]>("/api/webhooks/subscriptions"))!);
    }

    [Theory]
    [InlineData("http://tienda.ejemplo.com/hooks", "*")]
    [InlineData("no-es-url", "*")]
    [InlineData(Url, "customer")]
    public async Task InvalidSubscription_Returns400(string url, string eventType)
    {
        var api = await factory.NewAccountClientAsync();

        var response = await api.PostAsJsonAsync("/api/webhooks/subscriptions", new CreateSubscriptionRequest(url, [eventType]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task EmptyEventTypes_Returns400()
    {
        var api = await factory.NewAccountClientAsync();

        var response = await api.PostAsJsonAsync("/api/webhooks/subscriptions", new CreateSubscriptionRequest(Url, []));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Deliveries_FilterByStatusAndRejectUnknownStatus()
    {
        var api = await factory.NewAccountClientAsync();
        await SubscribeAsync(api, "*");
        await CreateCustomerAsync(api);

        Assert.Single(await DeliveriesAsync(api, "?status=pending"));
        Assert.Empty(await DeliveriesAsync(api, "?status=delivered"));
        Assert.Equal(HttpStatusCode.BadRequest, (await api.GetAsync("/api/webhooks/deliveries?status=enviada")).StatusCode);
    }

    [Fact]
    public async Task Dispatcher_WithLoggingSender_RecordsFailedAttemptAndSchedulesRetry()
    {
        var api = await factory.NewAccountClientAsync();
        await SubscribeAsync(api, "*");
        await CreateCustomerAsync(api);

        await using (var scope = factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<WebhookDispatcher>().DispatchDueAsync(500);

        var delivery = Assert.Single(await DeliveriesAsync(api));
        Assert.Equal("pending", delivery.Status);
        Assert.Equal(1, delivery.Attempt);
        Assert.Equal(LoggingWebhookSender.NotSentMessage, delivery.ResponseBody);
        Assert.True(delivery.NextRetryAt > delivery.AttemptedAt);
    }

    [Fact]
    public void Worker_IsNotRegisteredByDefault()
    {
        var hosted = factory.Services.GetServices<IHostedService>();

        Assert.DoesNotContain(hosted, s => s is WebhookDispatcherWorker);
    }

    private static async Task<CreatedSubscriptionResponse> SubscribeAsync(HttpClient api, params string[] eventTypes)
    {
        var response = await api.PostAsJsonAsync("/api/webhooks/subscriptions", new CreateSubscriptionRequest(Url, eventTypes));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedSubscriptionResponse>())!;
    }

    private static async Task<long> CreateCustomerAsync(HttpClient api)
    {
        var response = await api.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(TestApi.UniqueEmail()));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CustomerDetailResponse>())!.Id;
    }

    private static async Task<List<DeliveryResponse>> DeliveriesAsync(HttpClient api, string query = "") =>
        (await api.GetFromJsonAsync<List<DeliveryResponse>>($"/api/webhooks/deliveries{query}"))!;
}
