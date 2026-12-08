using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Crm.Tests;

// OpenTelemetry solo se enciende con OTEL_EXPORTER_OTLP_ENDPOINT. Con él, cada petición produce una traza
// con la empresa y sus consultas SQL como hijas, y su id es el mismo X-Trace-Id que llevan los logs.
// El exportador OTLP apunta a un puerto sin nadie: falla en segundo plano sin afectar a la API,
// y las trazas se leen de un exportador en memoria agregado solo para la prueba.
[Collection(IntegrationCollection.Name)]
public class OpenTelemetryTests(CrmApiFactory factory)
{
    [Fact]
    public async Task WithoutEndpoint_NothingIsRegistered()
    {
        await using var app = factory.WithWebHostBuilder(_ => { });

        Assert.Null(app.Services.GetService<TracerProvider>());
        Assert.Null(app.Services.GetService<MeterProvider>());
    }

    [Fact]
    public async Task WithEndpoint_TracesCarryTheAccountAndTheSameTraceIdAsTheLogs()
    {
        var spans = new List<Activity>();
        await using var app = factory.WithObservability(b =>
        {
            b.UseSetting("OTEL_EXPORTER_OTLP_ENDPOINT", "http://127.0.0.1:1");
            b.ConfigureTestServices(services =>
                services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddInMemoryExporter(spans)));
        });
        var account = await app.CreateClient().CreateAccountAsync("Empresa trazada");
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", account.ApiKey);

        var response = await client.GetAsync("/api/me");
        await client.GetAsync("/health/ready");
        app.Services.GetRequiredService<TracerProvider>().ForceFlush();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var traceId = response.Headers.GetValues("X-Trace-Id").Single();
        var server = Assert.Single(spans, s => s.Kind == ActivityKind.Server && s.TraceId.ToHexString() == traceId);
        Assert.Equal(account.AccountId, server.GetTagItem("crm.account_id"));
        Assert.Equal("apikey", server.GetTagItem("crm.auth_kind"));

        // La consulta de la API key y la de la cuenta cuelgan de la misma traza.
        Assert.Contains(spans, s => s.Source.Name == "Npgsql" && s.TraceId.ToHexString() == traceId);

        // Los health checks no generan trazas de servidor.
        Assert.DoesNotContain(spans, s => s.Kind == ActivityKind.Server && s.DisplayName.Contains("/health"));

        // Y el log por petición tiene el mismo id.
        Assert.Contains(app.Events("RequestCompleted"), r => r.State("TraceId") == traceId);
    }
}
