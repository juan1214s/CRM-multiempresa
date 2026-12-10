using Crm.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Crm.Infrastructure;

// Solo la usa la herramienta dotnet ef (migrations add, database update, migrations bundle).
// Existe para que generar una migración no dependa de arrancar la API: Program.cs pide la
// Admin key, configura OpenTelemetry, etc., y nada de eso hace falta para leer el modelo.
//
// Cadena de conexión: la variable de entorno ConnectionStrings__Crm, la misma que lee la API.
// "migrations add" y "migrations bundle" no se conectan, así que sin variable usan una cadena
// de relleno; "database update" y el bundle aceptan además --connection.
internal sealed class CrmDbContextDesignFactory : IDesignTimeDbContextFactory<CrmDbContext>
{
    private const string PlaceholderConnection = "Host=localhost;Database=crm_design_time";

    public CrmDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Crm");
        var options = new DbContextOptionsBuilder<CrmDbContext>()
            .UseNpgsql(string.IsNullOrWhiteSpace(connectionString) ? PlaceholderConnection : connectionString)
            .Options;
        return new CrmDbContext(options, new NoAccount());
    }

    // Una migración no consulta datos de ninguna empresa: con 0 el filtro de cuenta no deja ver nada.
    private sealed class NoAccount : ICurrentAccount
    {
        public long AccountId => 0;
        public bool IsAuthenticated => false;
    }
}
