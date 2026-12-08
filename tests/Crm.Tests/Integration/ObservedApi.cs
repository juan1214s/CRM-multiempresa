using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Crm.Tests;

// La API de las pruebas, pero con los logs capturados en memoria (FakeLogCollector) y la IP del
// cliente controlada: TestServer no tiene conexión real y deja RemoteIpAddress vacío.
// Cada prueba pide su propia instancia para no leer los logs de otra.
internal static class ObservedApi
{
    // La IP con la que "llega" la petición, antes de UseForwardedHeaders. Sin el encabezado, 127.0.0.1.
    public const string RemoteIpHeader = "X-Test-Remote-Ip";

    public static WebApplicationFactory<Program> WithObservability(
        this CrmApiFactory factory, Action<IWebHostBuilder>? configure = null) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureLogging(logging => logging.AddFakeLogging());
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, RemoteIpStartupFilter>());
            configure?.Invoke(builder);
        });

    public static FakeLogCollector Logs(this WebApplicationFactory<Program> app) => app.Services.GetFakeLogCollector();

    public static IReadOnlyList<FakeLogRecord> Events(this WebApplicationFactory<Program> app, string eventName) =>
        app.Logs().GetSnapshot().Where(r => r.Id.Name == eventName).ToList();

    public static string? State(this FakeLogRecord record, string key) => record.GetStructuredStateValue(key);

    // Todo lo que pudo quedar escrito de un log: mensaje, campos, scopes y excepción.
    public static string AllText(this WebApplicationFactory<Program> app) => string.Join("\n",
        app.Logs().GetSnapshot().Select(r =>
            $"{r.Message} | {string.Join(";", r.StructuredState ?? [])} | {string.Join(";", r.Scopes.Select(s => s?.ToString()))} | {r.Exception}"));

    private sealed class RemoteIpStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                var header = context.Request.Headers[RemoteIpHeader].ToString();
                context.Connection.RemoteIpAddress = header.Length > 0 ? IPAddress.Parse(header) : IPAddress.Loopback;
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
