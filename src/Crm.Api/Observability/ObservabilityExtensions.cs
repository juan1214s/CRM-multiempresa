using System.Net;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Logging.Console;

namespace Crm.Api;

public static class ObservabilityExtensions
{
    public const string ForwardedHeadersSection = "ForwardedHeaders";

    // El formato (json en producción, simple en desarrollo) se elige en appsettings. Aquí solo se evita
    // que el JSON escape las tildes (ó): un log no se pinta en HTML, así que no hace falta.
    public static IServiceCollection AddStructuredLogging(this IServiceCollection services) =>
        services.Configure<JsonConsoleFormatterOptions>(o =>
            o.JsonWriterOptions = o.JsonWriterOptions with { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    // X-Forwarded-For solo se cree si lo pone un proxy de confianza: el loopback (por defecto) y lo que
    // diga ForwardedHeaders:KnownProxies (IPs) o KnownNetworks (CIDR, por ejemplo la VPC del balanceador).
    // Si cualquiera pudiera mandarlo, un atacante elegiría la IP que queda en los logs y en la base.
    public static IServiceCollection AddClientAddress(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(ForwardedHeadersSection);
        var proxies = section.GetSection("KnownProxies").Get<string[]>() ?? [];
        var networks = section.GetSection("KnownNetworks").Get<string[]>() ?? [];

        services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            // Solo el último salto: es el que agregó nuestro balanceador; los anteriores los escribe el cliente.
            o.ForwardLimit = 1;
            foreach (var proxy in proxies)
                o.KnownProxies.Add(IPAddress.Parse(proxy));
            foreach (var network in networks)
                o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
        });
        return services;
    }
}
