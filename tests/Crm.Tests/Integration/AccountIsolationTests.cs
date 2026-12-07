using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using Crm.Application;
using Crm.Domain;
using Crm.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Crm.Tests;

// Prueba el filtro global directamente sobre el DbContext, sin pasar por la API:
// si alguna consulta futura olvida filtrar, estas pruebas lo detectan en la capa donde vive la regla.
[Collection(IntegrationCollection.Name)]
public class AccountIsolationTests(CrmApiFactory factory) : IAsyncLifetime
{
    // Toda entidad IAccountScoped debe estar aquí. La última prueba falla si aparece una nueva sin cubrir.
    private static readonly Type[] CoveredEntities =
    [
        typeof(ApiKey), typeof(Customer), typeof(Tag), typeof(TimelineEvent), typeof(CrmTask), typeof(Order),
        typeof(WebhookSubscription), typeof(User)
    ];

    private long _accountA;
    private long _accountB;

    public async Task InitializeAsync()
    {
        _accountA = await SeedAccountAsync("Aislamiento A");
        _accountB = await SeedAccountAsync("Aislamiento B");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public static TheoryData<Type> Entities()
    {
        var data = new TheoryData<Type>();
        foreach (var type in CoveredEntities)
            data.Add(type);
        return data;
    }

    [Theory]
    [MemberData(nameof(Entities))]
    public async Task EachScopedTable_ReturnsOnlyCurrentAccountRows(Type entityType)
    {
        await using var asA = CreateContext(_accountA);
        await using var asB = CreateContext(_accountB);

        var rowsA = await AccountIdsAsync(asA, entityType);
        var rowsB = await AccountIdsAsync(asB, entityType);

        Assert.NotEmpty(rowsA);
        Assert.All(rowsA, id => Assert.Equal(_accountA, id));
        Assert.NotEmpty(rowsB);
        Assert.All(rowsB, id => Assert.Equal(_accountB, id));
    }

    [Theory]
    [MemberData(nameof(Entities))]
    public async Task WithoutAuthenticatedAccount_ReturnsNothing(Type entityType)
    {
        await using var anonymous = CreateContext(0);

        Assert.Empty(await AccountIdsAsync(anonymous, entityType));
    }

    // webhook_deliveries no tiene account_id: su filtro pasa por la suscripción.
    [Fact]
    public async Task WebhookDeliveries_AreIsolatedThroughTheirSubscription()
    {
        await using var asA = CreateContext(_accountA);
        await using var anonymous = CreateContext(0);

        var ownersA = await asA.WebhookDeliveries.Select(d => d.Subscription.AccountId).ToListAsync();

        Assert.NotEmpty(ownersA);
        Assert.All(ownersA, id => Assert.Equal(_accountA, id));
        Assert.Empty(await anonymous.WebhookDeliveries.ToListAsync());
    }

    [Fact]
    public void EveryAccountScopedEntity_IsCoveredByTheseTests()
    {
        using var db = CreateContext(0);
        var scoped = db.Model.GetEntityTypes()
            .Select(t => t.ClrType)
            .Where(t => typeof(IAccountScoped).IsAssignableFrom(t))
            .OrderBy(t => t.Name)
            .ToArray();

        Assert.Equal(CoveredEntities.OrderBy(t => t.Name), scoped);
    }

    // Una empresa con al menos una fila en cada tabla con cuenta.
    private async Task<long> SeedAccountAsync(string name)
    {
        var (session, account) = await factory.NewAdminSessionAsync(name);
        var api = factory.ForAccount(account.ApiKey);

        // Primero la suscripción, para que los eventos siguientes creen entregas. Solo un admin
        // con sesión puede suscribir; se comprueba para que un 403 no deje la semilla sin entregas.
        var subscribed = await session.PostAsJsonAsync("/api/webhooks/subscriptions",
            new CreateSubscriptionRequest("https://tienda.ejemplo.com/hooks", ["*"]));
        Assert.Equal(HttpStatusCode.Created, subscribed.StatusCode);

        var customerResponse = await api.PostAsJsonAsync("/api/customers", new CreateCustomerRequest(TestApi.UniqueEmail()));
        var customerId = (await customerResponse.Content.ReadFromJsonAsync<CustomerDetailResponse>())!.Id;
        await api.PostAsJsonAsync($"/api/customers/{customerId}/tags", new AddTagRequest("vip"));
        await api.PostAsJsonAsync("/api/tasks", new CreateTaskRequest(customerId, "Llamar"));
        await api.PostAsJsonAsync("/api/orders", new CreateOrderRequest(
            customerId, $"ISO-{Guid.NewGuid():N}", "paid", "USD", [new OrderItemRequest("SKU", "Producto", 10m, 1)],
            null, 0, 0, 0, 10m, null, DateTimeOffset.UtcNow));
        return account.AccountId;
    }

    private CrmDbContext CreateContext(long accountId) => new(
        new DbContextOptionsBuilder<CrmDbContext>().UseNpgsql(factory.ConnectionString).Options,
        new FixedAccount(accountId));

    private static Task<List<long>> AccountIdsAsync(CrmDbContext db, Type entityType) =>
        (Task<List<long>>)typeof(AccountIsolationTests)
            .GetMethod(nameof(AccountIdsOfAsync), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(entityType)
            .Invoke(null, [db])!;

    private static Task<List<long>> AccountIdsOfAsync<T>(CrmDbContext db) where T : class, IAccountScoped =>
        db.Set<T>().Select(e => e.AccountId).ToListAsync();

    private sealed class FixedAccount(long accountId) : ICurrentAccount
    {
        public long AccountId => accountId;
        public bool IsAuthenticated => accountId > 0;
    }
}
