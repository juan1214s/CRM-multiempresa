using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Crm.Application;
using Crm.Domain;
using Crm.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Crm.Tests;

// Reclamar y entregar contra Postgres de verdad. La base es compartida por toda la colección y reclamar
// es un proceso del sistema (ve las entregas de todas las empresas), así que las pruebas comprueban sus
// propias entregas dentro del resultado, no el resultado exacto.
[Collection(IntegrationCollection.Name)]
public class WebhookDispatchTests(CrmApiFactory factory)
{
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    [Fact]
    public async Task Claim_ReservesTheDeliveryAndASecondClaimDoesNotReturnIt()
    {
        var deliveryId = await NewPendingDeliveryAsync();
        var now = DateTimeOffset.UtcNow;

        Assert.Contains(deliveryId, await ClaimAsync(now));
        Assert.DoesNotContain(deliveryId, await ClaimAsync(now));

        await using var db = factory.CreateDbContext();
        var lockedUntil = await db.Database
            .SqlQuery<DateTimeOffset?>($"SELECT locked_until AS \"Value\" FROM webhook_deliveries WHERE id = {deliveryId}")
            .SingleAsync();
        Assert.NotNull(lockedUntil);
        Assert.True(lockedUntil > now);
    }

    [Fact]
    public async Task ParallelClaims_GetDisjointSets()
    {
        // Primero se reservan las entregas que otras pruebas dejaron pendientes: así, hasta que venza esa
        // reserva, las únicas que tocan son las de esta prueba.
        await ClaimAsync(DateTimeOffset.UtcNow, batchSize: 100_000);
        var mine = new List<long>();
        for (var i = 0; i < 6; i++)
            mine.Add(await NewPendingDeliveryAsync());
        var now = DateTimeOffset.UtcNow;

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ClaimAsync(now, batchSize: 3)));

        var all = results.SelectMany(r => r).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        // Entre los cuatro reclamos caben 12 y solo tocan las 6 propias: salen todas, cada una una sola vez.
        Assert.All(mine, id => Assert.Single(all, x => x == id));
    }

    [Fact]
    public async Task ExpiredLease_IsClaimedAgain()
    {
        var deliveryId = await NewPendingDeliveryAsync();
        var now = DateTimeOffset.UtcNow;
        Assert.Contains(deliveryId, await ClaimAsync(now));

        // El proceso que la reservó murió sin marcarla: al vencer la reserva, otro la retoma.
        Assert.Contains(deliveryId, await ClaimAsync(now + Lease + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task Claim_SkipsDeactivatedSubscriptionsAndFutureRetries()
    {
        var api = await AdminAsync();
        var inactive = await SubscribeAsync(api, "https://inactiva.ejemplo.com/hooks");
        var future = await SubscribeAsync(api, "https://futura.ejemplo.com/hooks");
        await CreateCustomerAsync(api);
        Assert.Equal(HttpStatusCode.NoContent, (await api.DeleteAsync($"/api/webhooks/subscriptions/{inactive.Id}")).StatusCode);
        var deliveries = await DeliveriesAsync(api);
        var inactiveDelivery = deliveries.Single(d => d.SubscriptionId == inactive.Id).Id;
        var futureDelivery = deliveries.Single(d => d.SubscriptionId == future.Id).Id;
        await using (var db = factory.CreateDbContext())
            await db.Database.ExecuteSqlAsync(
                $"UPDATE webhook_deliveries SET next_retry_at = now() + interval '1 hour' WHERE id = {futureDelivery}");

        var claimed = await ClaimAsync(DateTimeOffset.UtcNow);

        Assert.DoesNotContain(inactiveDelivery, claimed);
        Assert.DoesNotContain(futureDelivery, claimed);
    }

    // Reclamar no tiene cuenta actual: ve las entregas de todas las empresas.
    [Fact]
    public async Task Claim_SeesDeliveriesOfEveryAccount()
    {
        var first = await NewPendingDeliveryAsync("Reclamar: empresa A");
        var second = await NewPendingDeliveryAsync("Reclamar: empresa B");

        var claimed = await ClaimAsync(DateTimeOffset.UtcNow);

        Assert.Contains(first, claimed);
        Assert.Contains(second, claimed);
    }

    // De punta a punta: el cliente nuevo crea la entrega, reclamar la pasa a la cola en memoria,
    // y la entrega llega firmada al sender y queda delivered en la API.
    [Fact]
    public async Task ClaimAndDeliver_MarksDeliveredWithAVerifiableSignature()
    {
        var api = await AdminAsync();
        var subscription = await SubscribeAsync(api, "https://ok.ejemplo.com/hooks");
        await CreateCustomerAsync(api);
        var sender = new RecordingSender(_ => new WebhookSendResult(true, 200, "ok"));

        await using var app = WithSender(sender);
        await ClaimAndDeliverAsync(app);

        var delivery = Assert.Single(await DeliveriesAsync(api));
        Assert.Equal("delivered", delivery.Status);
        Assert.Equal(1, delivery.Attempt);
        Assert.Equal(200, delivery.ResponseCode);
        Assert.Null(delivery.NextRetryAt);

        var sent = Assert.Single(sender.Requests, r => r.DeliveryId == delivery.Id);
        Assert.Equal(delivery.EventId, sent.EventId);
        Assert.True(new HmacWebhookSigner().Verify(subscription.Secret, sent.Body, sent.Signature, DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5)));
        using var body = JsonDocument.Parse(sent.Body);
        Assert.Equal("customer.created", body.RootElement.GetProperty("type").GetString());

        await using var db = factory.CreateDbContext();
        Assert.Null(await db.Database
            .SqlQuery<DateTimeOffset?>($"SELECT locked_until AS \"Value\" FROM webhook_deliveries WHERE id = {delivery.Id}")
            .SingleAsync());
    }

    [Fact]
    public async Task ClaimAndDeliver_FailureSchedulesTheRetryAndReleasesTheLease()
    {
        var api = await AdminAsync();
        await SubscribeAsync(api, "https://caida.ejemplo.com/hooks");
        await CreateCustomerAsync(api);
        var sender = new RecordingSender(r => r.Url.Contains("caida.ejemplo.com")
            ? new WebhookSendResult(false, 503, "mantenimiento")
            : new WebhookSendResult(true, 200, null));

        await using var app = WithSender(sender);
        await ClaimAndDeliverAsync(app);

        var delivery = Assert.Single(await DeliveriesAsync(api));
        Assert.Equal("pending", delivery.Status);
        Assert.Equal(1, delivery.Attempt);
        Assert.Equal(503, delivery.ResponseCode);
        Assert.Equal("mantenimiento", delivery.ResponseBody);
        Assert.True(delivery.NextRetryAt > delivery.AttemptedAt);

        // Ya intentada: un segundo reclamo no la vuelve a enviar hasta que toque el reintento.
        await ClaimAndDeliverAsync(app);
        Assert.Single(sender.Requests, r => r.DeliveryId == delivery.Id);
    }

    // Dos procesos con la misma entrega a la vez (por ejemplo, un mensaje repetido de SQS): el segundo
    // en guardar recibe un conflicto en vez de pisar el resultado del primero.
    [Fact]
    public async Task TwoProcessesSavingTheSameDelivery_TheSecondGetsAConflict()
    {
        var deliveryId = await NewPendingDeliveryAsync();
        var now = DateTimeOffset.UtcNow;
        await using var first = factory.Services.CreateAsyncScope();
        await using var second = factory.Services.CreateAsyncScope();
        var a = await first.ServiceProvider.GetRequiredService<IWebhookDeliveryRepository>().GetForDeliveryAsync(deliveryId);
        var b = await second.ServiceProvider.GetRequiredService<IWebhookDeliveryRepository>().GetForDeliveryAsync(deliveryId);

        a!.MarkDelivered(200, null, now);
        await first.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync();
        b!.MarkFailed(500, null, now);

        await Assert.ThrowsAsync<ConflictException>(() => second.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync());
        await using var db = factory.CreateDbContext();
        Assert.Equal(WebhookDeliveryStatus.Delivered,
            (await db.WebhookDeliveries.IgnoreQueryFilters().SingleAsync(d => d.Id == deliveryId)).Status);
    }

    private async Task<IReadOnlyList<long>> ClaimAsync(DateTimeOffset now, int batchSize = 500)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IWebhookDeliveryRepository>().ClaimDueAsync(now, batchSize, Lease);
    }

    private static async Task ClaimAndDeliverAsync(IServiceProvider services)
    {
        IReadOnlyList<long> ids;
        await using (var claimScope = services.CreateAsyncScope())
        {
            var clock = claimScope.ServiceProvider.GetRequiredService<TimeProvider>();
            ids = await claimScope.ServiceProvider.GetRequiredService<IWebhookDeliveryRepository>()
                .ClaimDueAsync(clock.GetUtcNow(), 500, Lease);
        }

        foreach (var id in ids)
        {
            await using var deliverScope = services.CreateAsyncScope();
            await deliverScope.ServiceProvider.GetRequiredService<WebhookDeliverer>().DeliverAsync(id);
        }
    }

    private static Task ClaimAndDeliverAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> app) =>
        ClaimAndDeliverAsync(app.Services);

    // Otra instancia de la API con el sender reemplazado: ninguna prueba hace POST a internet.
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> WithSender(IWebhookSender sender) =>
        factory.WithWebHostBuilder(b => b.ConfigureTestServices(services => services.AddSingleton(sender)));

    private async Task<long> NewPendingDeliveryAsync(string accountName = "Reclamar")
    {
        var api = await AdminAsync(accountName);
        await SubscribeAsync(api, "https://tienda.ejemplo.com/hooks");
        await CreateCustomerAsync(api);
        return Assert.Single(await DeliveriesAsync(api)).Id;
    }

    private async Task<HttpClient> AdminAsync(string name = "Despacho de webhooks") =>
        (await factory.NewAdminSessionAsync(name)).Session;

    private static async Task<CreatedSubscriptionResponse> SubscribeAsync(HttpClient api, string url)
    {
        var response = await api.PostAsJsonAsync("/api/webhooks/subscriptions", new CreateSubscriptionRequest(url, ["*"]));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedSubscriptionResponse>())!;
    }

    private static async Task CreateCustomerAsync(HttpClient api)
    {
        var response = await api.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(TestApi.UniqueEmail()));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task<List<DeliveryResponse>> DeliveriesAsync(HttpClient api) =>
        (await api.GetFromJsonAsync<List<DeliveryResponse>>("/api/webhooks/deliveries"))!;

    private sealed class RecordingSender(Func<WebhookRequest, WebhookSendResult> respond) : IWebhookSender
    {
        private readonly ConcurrentQueue<WebhookRequest> _requests = new();
        public IReadOnlyCollection<WebhookRequest> Requests => _requests;

        public Task<WebhookSendResult> SendAsync(WebhookRequest request, CancellationToken cancellationToken = default)
        {
            _requests.Enqueue(request);
            return Task.FromResult(respond(request));
        }
    }
}
