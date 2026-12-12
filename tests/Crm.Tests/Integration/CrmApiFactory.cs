using Crm.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;

namespace Crm.Tests;

// Un contenedor de Postgres para toda la colección: levantarlo tarda segundos,
// y cada prueba crea su propia cuenta, así que no se pisan entre sí.
public sealed class CrmApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminKey = "test-admin-key";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();

    public string ConnectionString => _postgres.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        // El esquema sale de las mismas migraciones que se aplican al desplegar: si una migración
        // está mal o falta, las pruebas fallan antes de que llegue a un servidor.
        await using (var db = CreateDbContext())
            await db.Database.MigrateAsync();

        // Variables de entorno y no ConfigureAppConfiguration: Program.cs lee la configuración
        // al arrancar, y así llega antes que appsettings.Development.json con la base local.
        Environment.SetEnvironmentVariable("ConnectionStrings__Crm", ConnectionString);
        Environment.SetEnvironmentVariable("Admin__Key", AdminKey);

        // Todas las pruebas llaman desde la misma IP y crean cuentas sin parar: con los límites reales
        // chocarían entre sí. Los límites se prueban aparte, con valores bajos (RateLimitingTests).
        Environment.SetEnvironmentVariable("RateLimiting__ApiKey__PermitLimit", "1000000");
        Environment.SetEnvironmentVariable("RateLimiting__Session__PermitLimit", "1000000");
        Environment.SetEnvironmentVariable("RateLimiting__AnonymousIp__PermitLimit", "1000000");
    }

    // Contexto directo sobre la base de pruebas, sin pasar por la API. accountId 0 no ve filas de ninguna empresa.
    public CrmDbContext CreateDbContext(long accountId = 0) =>
        new(new DbContextOptionsBuilder<CrmDbContext>().UseNpgsql(ConnectionString).Options, new FixedAccount(accountId));

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class IntegrationCollection : ICollectionFixture<CrmApiFactory>
{
    public const string Name = "Integración";
}
