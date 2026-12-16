using Crm.Application;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Crm.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // La cadena se lee al resolver el contexto y no al registrarlo: las pruebas de integración
        // cambian la configuración después de que Program.cs ya registró los servicios.
        services.AddDbContext<CrmDbContext>((sp, options) =>
        {
            var connectionString = sp.GetRequiredService<IConfiguration>().GetConnectionString("Crm");
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException("Falta ConnectionStrings:Crm en la configuración.");
            options.UseNpgsql(connectionString);
        });

        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<CrmDbContext>());
        services.AddScoped<IAccountRepository, AccountRepository>();
        services.AddScoped<IApiKeyRepository, ApiKeyRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<ILoginAttemptRepository, LoginAttemptRepository>();
        services.AddScoped<ICustomerRepository, CustomerRepository>();
        services.AddScoped<ITimelineReader, TimelineReader>();
        services.AddScoped<ITagRepository, TagRepository>();
        services.AddScoped<ITaskRepository, TaskRepository>();
        // Scoped y no singleton: la especificación de minSpent usa el DbContext de la petición.
        services.AddScoped<ICustomerSpecifications, CustomerSpecifications>();
        // Scoped por lo mismo: la subconsulta sobre clientes usa el DbContext de la petición.
        services.AddScoped<IOrderSpecifications, OrderSpecifications>();
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddSingleton<IApiKeyHasher, Sha256ApiKeyHasher>();
        services.AddSingleton<IPasswordHasher, IdentityPasswordHasher>();

        // Las claves que cifran la cookie de sesión se guardan en Postgres y no en el disco del contenedor:
        // si no, cada despliegue cerraría todas las sesiones, y con dos instancias detrás del balanceador
        // una no podría leer las cookies que firmó la otra.
        services.AddDataProtection()
            .SetApplicationName("crm")
            .PersistKeysToDbContext<CrmDbContext>();

        services.AddScoped<IWebhookSubscriptionRepository, WebhookSubscriptionRepository>();
        services.AddScoped<IWebhookDeliveryRepository, WebhookDeliveryRepository>();
        services.AddSingleton<IWebhookSigner, HmacWebhookSigner>();
        // El envío real. El handler sale de la política de salida (bloqueo de SSRF, sin redirecciones ni proxy);
        // IHttpClientFactory lo reutiliza y lo renueva. La política no se configura: no hay forma de apagarla.
        services.AddSingleton(WebhookEgressPolicy.Default);
        services.AddHttpClient<IWebhookSender, HttpWebhookSender>()
            .ConfigurePrimaryHttpMessageHandler(sp => sp.GetRequiredService<WebhookEgressPolicy>().CreateHandler());
        services.AddSingleton<IWebhookQueue, InProcessWebhookQueue>();

        var webhookSection = configuration.GetSection(WebhookOptions.SectionName);
        services.Configure<WebhookOptions>(webhookSection);
        // El worker ni siquiera se registra si está apagado: no hay un proceso en segundo plano
        // despertando cada 30 segundos para no hacer nada.
        if (webhookSection.Get<WebhookOptions>()?.DispatcherEnabled == true)
            services.AddHostedService<WebhookDispatcherWorker>();

        return services;
    }
}
