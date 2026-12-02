using Crm.Application;
using Crm.Domain;
using Crm.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Crm.Tests;

// Prueba el DbContext directamente: la falla del segundo guardado no se puede provocar desde la API.
[Collection(IntegrationCollection.Name)]
public class DomainEventTransactionTests(CrmApiFactory factory)
{
    [Fact]
    public async Task WhenSecondSaveFails_NeitherCustomerNorEventIsStored()
    {
        var accountId = await InsertAccountAsync();
        var email = TestApi.UniqueEmail();

        await using (var db = CreateContext(accountId, new FailOnSecondSaveInterceptor()))
        {
            db.Customers.Add(Customer.Create(accountId, email, "Ana", null, null));
            await Assert.ThrowsAsync<InvalidOperationException>(() => ((IUnitOfWork)db).SaveChangesAsync());
        }

        await using var check = CreateContext(accountId);
        Assert.False(await check.Customers.IgnoreQueryFilters().AnyAsync(c => c.Email == email));
        Assert.False(await check.Events.IgnoreQueryFilters().AnyAsync(e => e.AccountId == accountId));
    }

    [Fact]
    public async Task WhenBothSavesSucceed_EventPointsToNewCustomerId()
    {
        var accountId = await InsertAccountAsync();
        var customer = Customer.Create(accountId, TestApi.UniqueEmail(), "Ana", null, null);

        await using (var db = CreateContext(accountId))
        {
            db.Customers.Add(customer);
            await ((IUnitOfWork)db).SaveChangesAsync();
        }

        await using var check = CreateContext(accountId);
        var stored = await check.Events.SingleAsync(e => e.CustomerId == customer.Id);
        Assert.Equal("customer.created", stored.Type);
        Assert.Empty(customer.DomainEvents);
    }

    private CrmDbContext CreateContext(long accountId, params IInterceptor[] interceptors)
    {
        var options = new DbContextOptionsBuilder<CrmDbContext>()
            .UseNpgsql(factory.ConnectionString)
            .AddInterceptors(interceptors)
            .Options;
        return new CrmDbContext(options, new FixedAccount(accountId));
    }

    private async Task<long> InsertAccountAsync()
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("INSERT INTO accounts (name) VALUES ('Transacciones') RETURNING id", connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private sealed class FixedAccount(long accountId) : ICurrentAccount
    {
        public long AccountId => accountId;
        public bool IsAuthenticated => true;
    }

    private sealed class FailOnSecondSaveInterceptor : SaveChangesInterceptor
    {
        private int _saves;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            ++_saves == 2
                ? throw new InvalidOperationException("Falla simulada en el segundo guardado.")
                : base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}
