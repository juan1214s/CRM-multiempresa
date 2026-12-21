using System.Net;
using System.Text.Json;
using Crm.Api;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Crm.Tests;

[Collection(IntegrationCollection.Name)]
public class OriginVerifyTests(CrmApiFactory factory)
{
    private const string Secret = "secreto-prueba";

    [Fact]
    public async Task WithoutSecretConfigured_AllowsRequestsWithoutHeader()
    {
        var response = await factory.CreateClient().GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task WithSecretConfigured_RejectsMissingHeaderWithProblemDetailsAndSecurityHeaders()
    {
        await using var app = WithSecret(Secret);

        var response = await app.CreateClient().GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.True(response.Headers.CacheControl?.NoStore);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(403, doc.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("traceId").GetString()));
    }

    [Fact]
    public async Task WithSecretConfigured_RejectsWrongHeader()
    {
        await using var app = WithSecret(Secret);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add(OriginVerifyMiddleware.HeaderName, "secreto-incorrecto");

        var response = await app.CreateClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task WithSecretConfigured_RejectsDuplicateHeader()
    {
        await using var app = WithSecret(Secret);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add(OriginVerifyMiddleware.HeaderName, Secret);
        request.Headers.Add(OriginVerifyMiddleware.HeaderName, Secret);

        var response = await app.CreateClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task WithSecretConfigured_AllowsValidHeaderAndContinuesPipeline()
    {
        await using var app = WithSecret(Secret);
        var client = app.CreateClient();

        using var liveRequest = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        liveRequest.Headers.Add(OriginVerifyMiddleware.HeaderName, Secret);
        var liveResponse = await client.SendAsync(liveRequest);

        using var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        meRequest.Headers.Add(OriginVerifyMiddleware.HeaderName, Secret);
        var meResponse = await client.SendAsync(meRequest);

        Assert.Equal(HttpStatusCode.OK, liveResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, meResponse.StatusCode);
    }

    private WebApplicationFactory<Program> WithSecret(string secret) =>
        factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OriginVerify:Secret"] = secret
            })));
}
