using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Crm.Tests;

[Collection(IntegrationCollection.Name)]
public class HealthCheckTests(CrmApiFactory factory)
{
    [Theory]
    [InlineData("/health")]
    [InlineData("/health/live")]
    public async Task Liveness_IsOkWithoutCredentials(string path)
    {
        var response = await factory.CreateClient().GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ok", (await BodyAsync(response)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Readiness_IsOkWhenPostgresAnswers()
    {
        var response = await factory.CreateClient().GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await BodyAsync(response);
        Assert.Equal("ok", body.GetProperty("status").GetString());
        Assert.Equal("ok", body.GetProperty("checks").GetProperty("postgres").GetString());
    }

    [Fact]
    public async Task Readiness_Is503WithoutInternalDetailsWhenPostgresIsDown()
    {
        // Un puerto donde no escucha nadie: la conexión falla rápido.
        await using var app = factory.WithObservability(b => b.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Crm"] = "Host=127.0.0.1;Port=1;Database=crm;Username=crm;Password=secreta-de-prueba;Timeout=2"
            })));
        var client = app.CreateClient();

        var ready = await client.GetAsync("/health/ready");
        var live = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        var text = await ready.Content.ReadAsStringAsync();
        Assert.Equal("unavailable", JsonDocument.Parse(text).RootElement.GetProperty("checks").GetProperty("postgres").GetString());
        Assert.DoesNotContain("secreta-de-prueba", text);
        Assert.DoesNotContain("127.0.0.1", text);

        // Si la base cae, el proceso sigue vivo: reiniciarlo no arreglaría nada.
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);

        // El motivo queda en el log, para quien investiga.
        Assert.Contains(app.Logs().GetSnapshot(), r => r.Level >= LogLevel.Error && r.Message.Contains("postgres"));
    }

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
}
