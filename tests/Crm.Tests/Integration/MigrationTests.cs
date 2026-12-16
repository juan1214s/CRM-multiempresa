using Crm.Domain;
using Microsoft.EntityFrameworkCore;

namespace Crm.Tests;

// El esquema sale de las migraciones de EF Core: estas pruebas cuidan que modelo, migraciones y base coincidan.
[Collection(IntegrationCollection.Name)]
public class MigrationTests(CrmApiFactory factory)
{
    // Falla si alguien cambia una entidad o una configuración y olvida "dotnet ef migrations add":
    // sin esto, el cambio pasaría las pruebas de un desarrollador y rompería al desplegar.
    [Fact]
    public async Task Model_HasNoChangesWithoutMigration()
    {
        await using var db = factory.CreateDbContext();
        Assert.False(db.Database.HasPendingModelChanges(),
            "El modelo cambió sin migración: ejecuta dotnet ef migrations add <Nombre> (ver docs/arquitectura.md).");
    }

    [Fact]
    public async Task TestDatabase_HasEveryMigrationApplied()
    {
        await using var db = factory.CreateDbContext();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
    }

    // users.active y webhook_subscriptions.active tienen DEFAULT true en la base. Sin HasSentinel(true),
    // EF tomaría el false de C# como "sin asignar", omitiría la columna en el INSERT y se guardaría true:
    // una suscripción creada ya desactivada empezaría a recibir webhooks.
    [Fact]
    public async Task InsertingInactiveSubscription_StoresFalseDespiteDatabaseDefault()
    {
        await using var db = factory.CreateDbContext();
        var account = Account.Create("Migraciones");
        db.Accounts.Add(account);
        await db.SaveChangesAsync();

        var subscription = WebhookSubscription.Create(account.Id, "https://example.com/hook", ["*"]);
        subscription.Deactivate();
        db.WebhookSubscriptions.Add(subscription);
        await db.SaveChangesAsync();

        var stored = await db.Database
            .SqlQuery<bool>($"SELECT active AS \"Value\" FROM webhook_subscriptions WHERE id = {subscription.Id}")
            .SingleAsync();
        Assert.False(stored);
    }

    // La reserva de las entregas (WebhookDeliveryLease): sin esta columna, reclamar falla en la base.
    [Fact]
    public async Task WebhookDeliveries_HaveTheLeaseColumn()
    {
        await using var db = factory.CreateDbContext();
        var type = await db.Database
            .SqlQuery<string>($"SELECT data_type AS \"Value\" FROM information_schema.columns WHERE table_name = 'webhook_deliveries' AND column_name = 'locked_until'")
            .SingleAsync();
        Assert.Equal("timestamp with time zone", type);
    }

    // Los nombres de las restricciones llegan al cliente en el mensaje del 409 (CrmDbContext):
    // las migraciones deben conservar los nombres que tenía el esquema escrito a mano.
    [Theory]
    [InlineData("users_email_key")]
    [InlineData("ux_customers_account_email")]
    [InlineData("orders_account_id_external_id_key")]
    [InlineData("tags_account_id_name_key")]
    [InlineData("orders_check")]
    [InlineData("customers_account_id_fkey")]
    [InlineData("accounts_pkey")]
    public async Task Schema_KeepsPostgresConstraintNames(string name)
    {
        await using var db = factory.CreateDbContext();
        var count = await db.Database.SqlQuery<int>($"""
            SELECT (SELECT count(*) FROM pg_constraint WHERE conname = {name})::int
                 + (SELECT count(*) FROM pg_indexes WHERE schemaname = 'public' AND indexname = {name})::int AS "Value"
            """).SingleAsync();
        Assert.True(count > 0, $"No existe la restricción o índice {name}.");
    }
}
