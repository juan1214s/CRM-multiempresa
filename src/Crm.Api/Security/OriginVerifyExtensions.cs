namespace Crm.Api;

public static class OriginVerifyExtensions
{
    public const string SectionName = "OriginVerify";

    public static IServiceCollection AddOriginVerify(this IServiceCollection services, IConfiguration configuration) =>
        services.Configure<OriginVerifyOptions>(configuration.GetSection(SectionName));

    public static IApplicationBuilder UseOriginVerify(this IApplicationBuilder app) =>
        app.UseMiddleware<OriginVerifyMiddleware>();
}

// Sección OriginVerify de la configuración. Vacía en local; en AWS llega desde Secrets Manager o Parameter Store.
public sealed class OriginVerifyOptions
{
    public string? Secret { get; set; }
}
