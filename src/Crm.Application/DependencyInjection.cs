using Microsoft.Extensions.DependencyInjection;

namespace Crm.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<AccountService>();
        services.AddScoped<ApiKeyAuthenticator>();
        services.AddScoped<CustomerService>();
        services.AddScoped<TimelineService>();
        services.AddScoped<TagService>();
        services.AddScoped<TaskService>();
        services.AddScoped<OrderService>();
        return services;
    }
}
