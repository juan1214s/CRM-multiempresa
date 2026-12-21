using System.Net;
using System.Text.Encodings.Web;
using Crm.Application;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Logging.Console;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Crm.Api;

public static class ObservabilityExtensions
{
    public const string ForwardedHeadersSection = "ForwardedHeaders";

    // Variables estándar de OpenTelemetry: las entiende cualquier collector (ADOT en AWS, Aspire Dashboard en local).
    public const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";
    public const string ServiceNameKey = "OTEL_SERVICE_NAME";
    public const string DefaultServiceName = "crm-api";

    // Fracción de trazas que se guardan (0 a 1). 1 en desarrollo; en producción con mucho tráfico conviene
    // bajarla (0.1) para no pagar por millones de trazas iguales. Una traza que ya viene muestreada
    // desde otro servicio se respeta siempre (ParentBased).
    public const string TraceSampleRatioKey = "Observability:TraceSampleRatio";

    // El formato (json en producción, simple en desarrollo) se elige en appsettings. Aquí solo se evita
    // que el JSON escape las tildes (ó como ó): un log no se pinta en HTML, así que no hace falta.
    public static IServiceCollection AddStructuredLogging(this IServiceCollection services) =>
        services.Configure<JsonConsoleFormatterOptions>(o =>
            o.JsonWriterOptions = o.JsonWriterOptions with { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    // X-Forwarded-For solo se cree si lo pone un proxy de confianza: el loopback (por defecto) y lo que
    // diga ForwardedHeaders:KnownProxies (IPs) o KnownNetworks (CIDR, por ejemplo la VPC del balanceador).
    // Si cualquiera pudiera mandarlo, un atacante elegiría la IP que queda en los logs y en la base.
    // En AWS (CloudFront + API Gateway HTTP API) las IPs de borde rotan, así que se activa TrustAllProxies
    // (seguro solo porque OriginVerify garantiza que nadie se salte CloudFront) y ForwardLimit = 2.
    public static IServiceCollection AddClientAddress(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ForwardedHeadersOptions>()
            .Configure<IConfiguration>((o, config) =>
            {
                var section = config.GetSection(ForwardedHeadersSection);
                var forwardLimit = section.GetValue("ForwardLimit", 1);
                if (forwardLimit < 1)
                    throw new InvalidOperationException($"{ForwardedHeadersSection}:ForwardLimit debe ser al menos 1.");
                var trustAllProxies = section.GetValue("TrustAllProxies", false);
                var proxies = section.GetSection("KnownProxies").Get<string[]>() ?? [];
                var networks = section.GetSection("KnownNetworks").Get<string[]>() ?? [];

                o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                // Solo los últimos N saltos (los proxies propios); los anteriores los escribe el cliente.
                o.ForwardLimit = forwardLimit;
                if (trustAllProxies)
                {
                    o.KnownProxies.Clear();
                    o.KnownIPNetworks.Clear();
                }
                else
                {
                    foreach (var proxy in proxies)
                        o.KnownProxies.Add(IPAddress.Parse(proxy));
                    foreach (var network in networks)
                        o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
                }
            });
        return services;
    }

    // Trazas, métricas y logs por OTLP, solo si hay un destino configurado (OTEL_EXPORTER_OTLP_ENDPOINT).
    // Sin destino no se registra nada: ni listeners ni exportadores que intenten conectarse a la nada.
    // Los logs siguen saliendo por consola en JSON en cualquier caso; OTLP es un canal adicional.
    public static bool AddOpenTelemetryIfConfigured(this WebApplicationBuilder builder)
    {
        var configuration = builder.Configuration;
        if (string.IsNullOrWhiteSpace(configuration[OtlpEndpointKey]))
            return false;

        var serviceName = configuration[ServiceNameKey] is { Length: > 0 } name ? name : DefaultServiceName;
        var sampleRatio = Math.Clamp(configuration.GetValue(TraceSampleRatioKey, 1.0), 0.0, 1.0);

        builder.Logging.AddOpenTelemetry(o =>
        {
            o.IncludeScopes = true;
            o.IncludeFormattedMessage = true;
        });

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(r => r
                .AddService(serviceName, serviceVersion: typeof(ObservabilityExtensions).Assembly.GetName().Version?.ToString())
                .AddAttributes([new("deployment.environment.name", builder.Environment.EnvironmentName)]))
            .WithTracing(tracing => tracing
                .SetSampler(new ParentBasedSampler(new TraceIdRatioBasedSampler(sampleRatio)))
                // Igual que en los logs: los health checks son ruido. La empresa (crm.account_id) la agrega
                // ApiKeyMiddleware a la traza de la petición en cuanto sabe quién llama.
                .AddAspNetCoreInstrumentation(o => o.Filter = context => !context.Request.Path.StartsWithSegments("/health"))
                .AddHttpClientInstrumentation()
                // Npgsql publica sus propias trazas: cada consulta SQL queda como hija de la petición
                // (el texto con parámetros, nunca sus valores).
                .AddSource("Npgsql"))
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddMeter("System.Runtime", "Npgsql", CrmMetrics.MeterName))
            .UseOtlpExporter();

        return true;
    }
}
