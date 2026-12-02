using Crm.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Crm.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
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
        services.AddScoped<ICustomerRepository, CustomerRepository>();
        services.AddScoped<ITimelineReader, TimelineReader>();
        services.AddScoped<ITagRepository, TagRepository>();
        services.AddScoped<ITaskRepository, TaskRepository>();
        // Scoped y no singleton: la especificación de minSpent usa el DbContext de la petición.
        services.AddScoped<ICustomerSpecifications, CustomerSpecifications>();
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddSingleton<IApiKeyHasher, Sha256ApiKeyHasher>();
        return services;
    }
}
