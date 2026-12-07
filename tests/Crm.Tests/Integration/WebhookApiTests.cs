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
        var api = await AdminAsync();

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
        var a = await AdminAsync("Empresa A");
        var b = await AdminAsync("Empresa B");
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
        var api = await AdminAsync();
        await SubscribeAsync(api, "customer.tag_added");
        var customerId = await CreateCustomerAsync(api);

        await api.PostAsJsonAsync($"/api/customers/{customerId}/tags", new AddTagRequest("vip"));

        Assert.Equal(["customer.tag_added"], (await DeliveriesAsync(api)).Select(d => d.EventType));
    }

    [Fact]
    public async Task OneEventWithTwoSubscriptions_CreatesTwoDeliveries()
    {
        var api = await AdminAsync();
        await SubscribeAsync(api, "*");
        await SubscribeAsync(api, "customer.created");

        await CreateCustomerAsync(api);

        Assert.Equal(2, (await DeliveriesAsync(api)).Count);
    }

    [Fact]
    public async Task DeactivatedSubscription_ReceivesNothing()
    {
        var api = await AdminAsync();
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
        var owner = await AdminAsync("Empresa A");
        var other = await AdminAsync("Empresa B");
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
        var api = await AdminAsync();

        var response = await api.PostAsJsonAsync("/api/webhooks/subscriptions", new CreateSubscriptionRequest(url, [eventType]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task EmptyEventTypes_Returns400()
    {
        var api = await AdminAsync();

        var response = await api.PostAsJsonAsync("/api/webhooks/subscriptions", new CreateSubscriptionRequest(Url, []));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Deliveries_FilterByStatusAndRejectUnknownStatus()
    {
        var api = await AdminAsync();
        await SubscribeAsync(api, "*");
        await CreateCustomerAsync(api);

        Assert.Single(await DeliveriesAsync(api, "?status=pending"));
        Assert.Empty(await DeliveriesAsync(api, "?status=delivered"));
        Assert.Equal(HttpStatusCode.BadRequest, (await api.GetAsync("/api/webhooks/deliveries?status=enviada")).StatusCode);
    }

    [Fact]
    public async Task Dispatcher_WithLoggingSender_RecordsFailedAttemptAndSchedulesRetry()
    {
        var api = await AdminAsync();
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

    // Una suscripción decide a qué URL salen los datos de los clientes: solo un admin con sesión
    // puede gestionarlas. Se prueban las cuatro rutas, porque el permiso está en el grupo y una
    // ruta nueva fuera del grupo quedaría abierta.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithApiKey_AllRoutesReturn403_EvenAFullKey(bool readOnly)
    {
        var (session, _) = await factory.NewAdminSessionAsync("Webhooks: con API key");
        var subscription = await SubscribeAsync(session, "*");
        var keyResponse = await session.PostAsJsonAsync("/api/api-keys", new CreateApiKeyRequest("Tienda", readOnly));
        var api = factory.ForAccount((await keyResponse.Content.ReadFromJsonAsync<CreatedApiKeyResponse>())!.ApiKey);

        await AssertAllRoutesForbiddenAsync(api, subscription.Id);
        // La key sigue sirviendo para lo demás: el 403 es de webhooks, no de la key.
        Assert.Equal(HttpStatusCode.OK, (await api.GetAsync("/api/customers")).StatusCode);
    }

    [Fact]
    public async Task WithTheAccountsInitialKey_AllRoutesReturn403()
    {
        var account = await factory.CreateClient().CreateAccountAsync("Webhooks: key inicial");

        await AssertAllRoutesForbiddenAsync(factory.ForAccount(account.ApiKey), 1);
    }

    [Fact]
    public async Task AsMember_AllRoutesReturn403_AndNothingIsCreated()
    {
        var (session, account) = await factory.NewAdminSessionAsync("Webhooks: como miembro");
        var subscription = await SubscribeAsync(session, "*");
        await factory.ExecuteSqlAsync("UPDATE users SET role = 'member' WHERE id = @id", account.OwnerInvitation.UserId);

        await AssertAllRoutesForbiddenAsync(session, subscription.Id);

        // Ni la suscripción nueva se creó ni la existente se desactivó.
        await factory.ExecuteSqlAsync("UPDATE users SET role = 'admin' WHERE id = @id", account.OwnerInvitation.UserId);
        var listed = Assert.Single((await session.GetFromJsonAsync<SubscriptionResponse[]>("/api/webhooks/subscriptions"))!);
        Assert.True(listed.Active);
    }

    [Fact]
    public async Task Forbidden_ExplainsWhyInProblemDetails()
    {
        var account = await factory.CreateClient().CreateAccountAsync("Webhooks: mensaje");

        var response = await factory.ForAccount(account.ApiKey).GetAsync("/api/webhooks/subscriptions");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("iniciar sesión", await response.Content.ReadAsStringAsync());
    }

    private static async Task AssertAllRoutesForbiddenAsync(HttpClient client, long subscriptionId)
    {
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync("/api/webhooks/subscriptions", new CreateSubscriptionRequest("https://atacante.ejemplo.com/x", ["*"]))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/webhooks/subscriptions")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync($"/api/webhooks/subscriptions/{subscriptionId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/webhooks/deliveries")).StatusCode);
    }

    private async Task<HttpClient> AdminAsync(string name = "Empresa de prueba") =>
        (await factory.NewAdminSessionAsync(name)).Session;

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
