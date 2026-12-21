using System.Net;
using System.Reflection;
using System.Text.Json;
using Crm.Application;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

namespace Crm.Tests;

// El log por petición es lo que se filtra en CloudWatch: estas pruebas fijan sus campos,
// que el traceId de la respuesta lleve al log correcto y que nunca se escriba un secreto.
[Collection(IntegrationCollection.Name)]
public class LoggingTests(CrmApiFactory factory)
{
    private const string RequestCompleted = "RequestCompleted";

    [Fact]
    public async Task Success_LogsOneRequestWithAccountRouteAndTrace()
    {
        await using var app = factory.WithObservability();
        var account = await app.CreateClient().CreateAccountAsync("Empresa con logs");
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", account.ApiKey);

        var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var log = Assert.Single(app.Events(RequestCompleted), r => r.State("Route") == "/api/me");
        Assert.Equal(LogLevel.Information, log.Level);
        Assert.Equal("GET", log.State("Method"));
        Assert.Equal("200", log.State("StatusCode"));
        Assert.Equal(account.AccountId.ToString(), log.State("AccountId"));
        Assert.Equal("apikey", log.State("AuthKind"));
        Assert.False(string.IsNullOrEmpty(log.State("ApiKeyId")));
        Assert.Equal("127.0.0.1", log.State("ClientIp"));
        Assert.True(double.Parse(log.State("ElapsedMs")!, System.Globalization.CultureInfo.InvariantCulture) >= 0);
        Assert.Equal(response.Headers.GetValues("X-Trace-Id").Single(), log.State("TraceId"));
    }

    [Fact]
    public async Task NotFound_UsesRouteTemplateAndBodyTraceIdMatchesLog()
    {
        await using var app = factory.WithObservability();
        var account = await app.CreateClient().CreateAccountAsync("Empresa 404");
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", account.ApiKey);

        var response = await client.GetAsync("/api/customers/987654321");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var traceId = body.RootElement.GetProperty("traceId").GetString();
        Assert.Matches("^[0-9a-f]{32}$", traceId);

        var log = Assert.Single(app.Events(RequestCompleted), r => r.State("TraceId") == traceId);
        Assert.Equal("/api/customers/{id:long}", log.State("Route"));
        Assert.Equal("/api/customers/987654321", log.State("Path"));
        Assert.Equal("404", log.State("StatusCode"));
        Assert.Equal(LogLevel.Information, log.Level);
    }

    [Fact]
    public async Task Unauthorized_IsWarningAndNeverWritesTheKey()
    {
        await using var app = factory.WithObservability();
        const string fakeKey = "crm_EstaKeyNoExisteYNoDebeAparecer";
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", fakeKey);

        var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var log = Assert.Single(app.Events(RequestCompleted));
        Assert.Equal(LogLevel.Warning, log.Level);
        Assert.Null(log.State("AccountId"));
        Assert.Null(log.State("AuthKind"));
        Assert.DoesNotContain("EstaKeyNoExiste", app.AllText());
    }

    [Fact]
    public async Task UnhandledError_IsLoggedWithAccountAndTheClientOnlyGetsAGenericMessage()
    {
        const string internalDetail = "detalle interno que no debe salir: SELECT * FROM accounts";
        await using var app = factory.WithObservability(b => b.ConfigureTestServices(services =>
            services.AddScoped(_ => ThrowingProxy<IAccountRepository>.Create(internalDetail))));
        var account = await factory.CreateClient().CreateAccountAsync("Empresa con 500");
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", account.ApiKey);

        var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("SELECT", await response.Content.ReadAsStringAsync());

        var request = Assert.Single(app.Events(RequestCompleted));
        Assert.Equal(LogLevel.Error, request.Level);
        Assert.Equal("/api/me", request.State("Route"));
        Assert.Equal("500", request.State("StatusCode"));

        var error = Assert.Single(app.Events("UnhandledException"));
        Assert.Equal(account.AccountId.ToString(), error.State("AccountId"));
        Assert.Equal(request.State("TraceId"), error.State("TraceId"));
        Assert.Contains(internalDetail, error.Exception!.ToString());
    }

    [Fact]
    public async Task Health_IsNotLogged()
    {
        await using var app = factory.WithObservability();

        Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().GetAsync("/health")).StatusCode);

        Assert.Empty(app.Events(RequestCompleted));
    }

    [Fact]
    public async Task ForwardedFor_IsTrustedOnlyFromAKnownProxy()
    {
        await using var app = factory.WithObservability();
        var client = app.CreateClient();

        // Desde el loopback (proxy de confianza por defecto): manda X-Forwarded-For.
        var fromProxy = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        fromProxy.Headers.Add("X-Forwarded-For", "203.0.113.9");
        await client.SendAsync(fromProxy);

        // Desde una IP cualquiera: el encabezado se ignora, si no cualquiera elegiría su IP en el log.
        var spoofed = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        spoofed.Headers.Add(ObservedApi.RemoteIpHeader, "198.51.100.4");
        spoofed.Headers.Add("X-Forwarded-For", "203.0.113.66");
        await client.SendAsync(spoofed);

        var ips = app.Events(RequestCompleted).Select(r => r.State("ClientIp")).ToList();
        Assert.Equal(["203.0.113.9", "198.51.100.4"], ips);
    }

    [Fact]
    public async Task ForwardedFor_ExtractsClientIpAcrossMultipleTrustedHopsIgnoringSpoofedHeader()
    {
        await using var app = factory.WithObservability(b => b.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:ForwardLimit"] = "2",
                ["ForwardedHeaders:TrustAllProxies"] = "true"
            })));
        var client = app.CreateClient();

        // Orden de saltos: IP falsa del cliente, IP real agregada por CloudFront, IP de CloudFront agregada por API Gateway.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Add(ObservedApi.RemoteIpHeader, "198.51.100.4");
        request.Headers.Add("X-Forwarded-For", "1.2.3.4, 203.0.113.10, 130.176.50.12");
        await client.SendAsync(request);

        var ip = Assert.Single(app.Events(RequestCompleted)).State("ClientIp");
        Assert.Equal("203.0.113.10", ip);
    }

    [Theory]
    [InlineData("Production", "json")]
    [InlineData("Development", "simple")]
    public async Task ConsoleFormatter_IsJsonInProductionAndSimpleInDevelopment(string environment, string formatter)
    {
        await using var app = factory.WithWebHostBuilder(b => b.UseEnvironment(environment));

        var options = app.Services.GetRequiredService<IOptionsMonitor<ConsoleLoggerOptions>>().CurrentValue;

        Assert.Equal(formatter, options.FormatterName);
    }

    // Un repositorio que falla en cualquier método: provoca un 500 real sin tocar el código de producción.
    public class ThrowingProxy<T> : DispatchProxy where T : class
    {
        private string _message = "";

        public static T Create(string message)
        {
            var proxy = DispatchProxy.Create<T, ThrowingProxy<T>>();
            ((ThrowingProxy<T>)(object)proxy)._message = message;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            throw new InvalidOperationException(_message);
    }
}
