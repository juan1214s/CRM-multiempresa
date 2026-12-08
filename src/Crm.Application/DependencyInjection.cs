using Microsoft.Extensions.DependencyInjection;

namespace Crm.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<AccountService>();
        services.AddScoped<ApiKeyAuthenticator>();
        services.AddScoped<AuthService>();
        services.AddScoped<ApiKeyService>();
        services.AddScoped<UserService>();
        services.AddScoped<CustomerService>();
        services.AddScoped<TimelineService>();
        services.AddScoped<TagService>();
        services.AddScoped<TaskService>();
        services.AddScoped<OrderService>();
        services.AddScoped<WebhookService>();
        services.AddScoped<WebhookDispatcher>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<CrmMetrics>();
        return services;
    }
}
