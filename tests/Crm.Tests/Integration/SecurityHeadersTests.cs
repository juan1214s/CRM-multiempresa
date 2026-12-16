using System.Net;
using Crm.Application;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Crm.Tests;

// Cabeceras de seguridad: no-store, nosniff y CORP en toda respuesta (también en los errores),
// HSTS solo por HTTPS fuera de Desarrollo, y sin la cabecera Server.
[Collection(IntegrationCollection.Name)]
public class SecurityHeadersTests(CrmApiFactory factory)
{
    // El valor por defecto (appsettings.json): un día y sin subdominios, para un despliegue nuevo.
    private const string Hsts = "max-age=86400";

    private static void AssertSecurityHeaders(HttpResponseMessage response)
    {
        var where = $"{(int)response.StatusCode} {response.RequestMessage?.RequestUri?.AbsolutePath}";
        Assert.True(response.Headers.CacheControl?.NoStore, $"{where} sin Cache-Control: no-store");
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("same-origin", Assert.Single(response.Headers.GetValues("Cross-Origin-Resource-Policy")));
    }

    [Fact]
    public async Task EveryResponse_SuccessOrError_CarriesTheSecurityHeaders()
    {
        var api = await factory.NewAdminSessionAsync("Cabeceras: respuestas");
        var anonymous = factory.CreateClient();

        AssertSecurityHeaders(await api.Session.GetAsync("/api/me"));            // 200 con sesión
        AssertSecurityHeaders(await anonymous.GetAsync("/api/customers"));       // 401
        AssertSecurityHeaders(await api.Session.GetAsync("/api/customers/999999999")); // 404 del endpoint
        AssertSecurityHeaders(await anonymous.GetAsync("/no-existe"));           // 404 sin ruta
        AssertSecurityHeaders(await anonymous.GetAsync("/health/live"));         // health
    }

    [Fact]
    public async Task UnhandledError_StillCarriesTheSecurityHeaders()
    {
        // El manejador de excepciones limpia los encabezados al armar el 500: deben llegar igual.
        await using var app = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddScoped(_ => LoggingTests.ThrowingProxy<IAccountRepository>.Create("falla de prueba"))));
        var account = await factory.CreateClient().CreateAccountAsync("Cabeceras: 500");
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", account.ApiKey);

        var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        AssertSecurityHeaders(response);
    }

    [Fact]
    public async Task Hsts_IsSentOverHttpsOutsideDevelopment()
    {
        await using var app = factory.WithWebHostBuilder(b => b.UseEnvironment("Production"));
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://crm.ejemplo.com") });

        var response = await client.GetAsync("/health/live");

        Assert.Equal(Hsts, Assert.Single(response.Headers.GetValues("Strict-Transport-Security")));
    }

    [Fact]
    public async Task Hsts_IsNotSentOverPlainHttp()
    {
        // Por HTTP no tiene efecto (el navegador la ignora) y podría inyectarla cualquiera en la red.
        await using var app = factory.WithWebHostBuilder(b => b.UseEnvironment("Production"));
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://crm.ejemplo.com") });

        var response = await client.GetAsync("/health/live");

        Assert.False(response.Headers.Contains("Strict-Transport-Security"));
    }

    [Fact]
    public async Task Hsts_BehindATrustedProxy_FollowsXForwardedProto()
    {
        // El balanceador termina el HTTPS y llega por HTTP: X-Forwarded-Proto dice qué usó el cliente.
        await using var app = factory.WithObservability(b => b.UseEnvironment("Production"));
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://crm.ejemplo.com") });

        var fromProxy = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        fromProxy.Headers.Add("X-Forwarded-Proto", "https");
        Assert.Equal(Hsts, Assert.Single((await client.SendAsync(fromProxy)).Headers.GetValues("Strict-Transport-Security")));

        // Desde una IP que no es proxy de confianza, el encabezado se ignora.
        var spoofed = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        spoofed.Headers.Add(ObservedApi.RemoteIpHeader, "198.51.100.4");
        spoofed.Headers.Add("X-Forwarded-Proto", "https");
        Assert.False((await client.SendAsync(spoofed)).Headers.Contains("Strict-Transport-Security"));
    }

    [Fact]
    public async Task Hsts_IsNotSentInDevelopment()
    {
        // En local se usa HTTP: si el navegador recordara HSTS, el dominio quedaría inservible sin certificado.
        await using var app = factory.WithWebHostBuilder(b => b.UseEnvironment("Development"));
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://crm.ejemplo.com") });

        var response = await client.GetAsync("/health/live");

        Assert.False(response.Headers.Contains("Strict-Transport-Security"));
    }

    [Theory]
    [InlineData("365", "true", "max-age=31536000; includeSubDomains")]
    [InlineData("7", "false", "max-age=604800")]
    [InlineData("0", "false", "max-age=0")] // le dice al navegador que olvide la regla
    public async Task Hsts_DurationAndSubdomains_ComeFromConfiguration(string days, string subdomains, string expected)
    {
        await using var app = factory.WithWebHostBuilder(b => b
            .UseEnvironment("Production")
            .UseSetting("Hsts:MaxAgeDays", days)
            .UseSetting("Hsts:IncludeSubDomains", subdomains));
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://crm.ejemplo.com") });

        var response = await client.GetAsync("/health/live");

        Assert.Equal(expected, Assert.Single(response.Headers.GetValues("Strict-Transport-Security")));
    }

    [Fact]
    public void Hsts_NegativeDuration_PreventsStartup()
    {
        // Mejor no arrancar que arrancar con una regla que nadie entiende.
        using var app = factory.WithWebHostBuilder(b => b.UseSetting("Hsts:MaxAgeDays", "-1"));

        var error = Assert.ThrowsAny<OptionsValidationException>(() => app.CreateClient());
        Assert.Contains("Hsts:MaxAgeDays", error.Message);
    }

    [Fact]
    public void Kestrel_DoesNotSendTheServerHeader()
    {
        // TestServer no usa Kestrel, así que se comprueba la opción que lee Kestrel al arrancar.
        var options = factory.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value;

        Assert.False(options.AddServerHeader);
    }
}
