using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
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

        await using (var connection = new NpgsqlConnection(ConnectionString))
        {
            await connection.OpenAsync();
            var schema = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "db", "crm.sql"));
            await using var command = new NpgsqlCommand(schema, connection);
            await command.ExecuteNonQueryAsync();
        }

        // Variables de entorno y no ConfigureAppConfiguration: Program.cs lee la configuración
        // al arrancar, y así llega antes que appsettings.Development.json con la base local.
        Environment.SetEnvironmentVariable("ConnectionStrings__Crm", ConnectionString);
        Environment.SetEnvironmentVariable("Admin__Key", AdminKey);
    }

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
