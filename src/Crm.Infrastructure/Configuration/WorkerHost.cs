using System.Text.Encodings.Web;
using Crm.Application;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

namespace Crm.Infrastructure;

// Arranque compartido para las Lambdas de webhooks (sin servidor HTTP ni referencia a Crm.Api).
// Reutiliza AddAwsConfiguration, AddApplication y AddInfrastructure igual que la API.
public static class WorkerHost
{
    public static ServiceProvider BuildServiceProvider(
        Action<IConfigurationBuilder>? configure = null,
        Action<IServiceCollection, IConfiguration>? configureServices = null)
    {
        var configBuilder = new ConfigurationBuilder()
            .AddEnvironmentVariables();
        configure?.Invoke(configBuilder);
        configBuilder.AddAwsConfiguration();
        var configuration = configBuilder.Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging(logging =>
        {
            logging.ClearProviders();
            logging.AddJsonConsole(o =>
            {
                o.IncludeScopes = true;
                o.UseUtcTimestamp = true;
                o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
                o.JsonWriterOptions = o.JsonWriterOptions with
                {
                    Indented = false,
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                };
            });
        });

        // Sin petición HTTP: el filtro global por cuenta queda cerrado en 0 por seguridad.
        // Los repositorios de webhooks consultan explícitamente entregas de todas las cuentas.
        services.AddSingleton<ICurrentAccount>(SystemCurrentAccount.Instance);
        services.AddApplication();
        services.AddInfrastructure(configuration);
        configureServices?.Invoke(services, configuration);

        return services.BuildServiceProvider();
    }

    private sealed class SystemCurrentAccount : ICurrentAccount
    {
        public static readonly SystemCurrentAccount Instance = new();
        public long AccountId => 0;
        public bool IsAuthenticated => false;
    }
}
