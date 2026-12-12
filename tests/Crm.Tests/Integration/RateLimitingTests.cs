using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Crm.Api;
using Crm.Application;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;

namespace Crm.Tests;

// Límite de peticiones: por API key y por usuario en /api, por IP en las rutas sin credencial.
// Cada prueba levanta su propia instancia con límites bajos, así los contadores empiezan en cero.
// Las cuentas se preparan con el cliente de la factoría compartida (límites altos), que usa la misma base:
// solo las peticiones que se quieren contar pasan por la instancia limitada.
[Collection(IntegrationCollection.Name)]
public class RateLimitingTests(CrmApiFactory factory)
{
    private const int Limit = 3;
    private const string WrongPassword = "una clave equivocada pero larga";

    // Ventana larga a propósito: si venciera en medio de la prueba, el contador volvería a cero.
    private WebApplicationFactory<Program> LimitedApi() =>
        factory.WithObservability(builder => builder.ConfigureServices(services =>
            services.PostConfigure<RateLimitingOptions>(o =>
            {
                o.ApiKey = new RateLimitRule { PermitLimit = Limit, WindowSeconds = 600 };
                o.Session = new RateLimitRule { PermitLimit = Limit, WindowSeconds = 600 };
                o.AnonymousIp = new RateLimitRule { PermitLimit = Limit, WindowSeconds = 600 };
            })));

    private static HttpClient WithKey(WebApplicationFactory<Program> app, string apiKey)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(ApiKeyMiddleware.HeaderName, apiKey);
        return client;
    }

    private static HttpClient FromIp(WebApplicationFactory<Program> app, string ip)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add(ObservedApi.RemoteIpHeader, ip);
        return client;
    }

    private static async Task<List<HttpStatusCode>> SendAsync(int times, Func<Task<HttpResponseMessage>> send)
    {
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < times; i++)
            codes.Add((await send()).StatusCode);
        return codes;
    }

    private static List<HttpStatusCode> Expected(int ok, HttpStatusCode okCode, int rejected) =>
        [.. Enumerable.Repeat(okCode, ok), .. Enumerable.Repeat(HttpStatusCode.TooManyRequests, rejected)];

    [Fact]
    public async Task ApiKey_OverTheLimit_Gets429WithRetryAfterAndTheUsualErrorBody()
    {
        await using var app = LimitedApi();
        var account = await factory.CreateClient().CreateAccountAsync("Límite: key");
        var api = WithKey(app, account.ApiKey);

        Assert.Equal(Expected(Limit, HttpStatusCode.OK, 0), await SendAsync(Limit, () => api.GetAsync("/api/me")));
        var rejected = await api.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        var retryAfter = int.Parse(Assert.Single(rejected.Headers.GetValues("Retry-After")));
        Assert.InRange(retryAfter, 1, 600);
        Assert.Equal("application/problem+json", rejected.Content.Headers.ContentType?.MediaType);
        var body = (await rejected.Content.ReadFromJsonAsync<ProblemBody>())!;
        Assert.Equal(429, body.Status);
        Assert.Contains("Retry-After", body.Title);
    }

    [Fact]
    public async Task ApiKeys_OfTheSameAccountAndOfOtherAccounts_HaveTheirOwnCounters()
    {
        await using var app = LimitedApi();
        var (session, first) = await factory.NewAdminSessionAsync("Límite: dos keys");
        var second = (await (await session.PostAsJsonAsync("/api/api-keys", new CreateApiKeyRequest("Segunda")))
            .Content.ReadFromJsonAsync<CreatedApiKeyResponse>())!;
        var other = await factory.CreateClient().CreateAccountAsync("Límite: otra empresa");

        var firstApi = WithKey(app, first.ApiKey);
        await SendAsync(Limit, () => firstApi.GetAsync("/api/me"));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await firstApi.GetAsync("/api/me")).StatusCode);

        // La primera key agotada no frena a la segunda de su empresa ni a la de otra empresa.
        Assert.Equal(Expected(Limit, HttpStatusCode.OK, 1), await SendAsync(Limit + 1, () => WithKey(app, second.ApiKey).GetAsync("/api/me")));
        Assert.Equal(Expected(Limit, HttpStatusCode.OK, 1), await SendAsync(Limit + 1, () => WithKey(app, other.ApiKey).GetAsync("/api/me")));
    }

    [Fact]
    public async Task Session_HasItsOwnLimitApartFromTheAccountKey()
    {
        await using var app = LimitedApi();
        var account = await factory.CreateClient().CreateAccountAsync("Límite: sesión");
        await factory.AcceptInvitationAsync(account.OwnerInvitation.Token);

        // El login cuenta en el límite por IP, no en el de la sesión.
        var session = app.CreateClient();
        Assert.Equal(HttpStatusCode.OK,
            (await session.PostAsJsonAsync("/auth/login", new LoginRequest(account.OwnerInvitation.Email, TestApi.Password))).StatusCode);

        var keyApi = WithKey(app, account.ApiKey);
        await SendAsync(Limit, () => keyApi.GetAsync("/api/me"));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await keyApi.GetAsync("/api/me")).StatusCode);

        Assert.Equal(Expected(Limit, HttpStatusCode.OK, 1), await SendAsync(Limit + 1, () => session.GetAsync("/api/me")));
    }

    [Fact]
    public async Task Login_IsLimitedByIpEvenWhenTheEmailChanges()
    {
        await using var app = LimitedApi();
        var attacker = FromIp(app, "203.0.113.50");

        // Cada intento con un email distinto: el bloqueo por email (LoginThrottle) no lo frena, el límite por IP sí.
        var codes = await SendAsync(Limit + 2, () =>
            attacker.PostAsJsonAsync("/auth/login", new LoginRequest(TestApi.UniqueEmail("rociado"), WrongPassword)));

        Assert.Equal(Expected(Limit, HttpStatusCode.Unauthorized, 2), codes);

        // Otra IP no comparte el contador.
        var other = FromIp(app, "203.0.113.51");
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await other.PostAsJsonAsync("/auth/login", new LoginRequest(TestApi.UniqueEmail("otro"), WrongPassword))).StatusCode);
    }

    [Fact]
    public async Task Login_BehindATrustedProxy_CountsByTheForwardedIp()
    {
        await using var app = LimitedApi();
        var client = app.CreateClient(); // llega desde el loopback, proxy de confianza por defecto

        Task<HttpResponseMessage> LoginFrom(string ip)
        {
            var message = new HttpRequestMessage(HttpMethod.Post, "/auth/login")
            {
                Content = JsonContent.Create(new LoginRequest(TestApi.UniqueEmail("proxy"), WrongPassword))
            };
            message.Headers.Add("X-Forwarded-For", ip);
            return client.SendAsync(message);
        }

        Assert.Equal(Expected(Limit, HttpStatusCode.Unauthorized, 1), await SendAsync(Limit + 1, () => LoginFrom("198.51.100.10")));
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginFrom("198.51.100.11")).StatusCode);
    }

    [Fact]
    public async Task AcceptInvitationAndAccountCreation_ShareTheIpLimit()
    {
        await using var app = LimitedApi();
        var client = FromIp(app, "203.0.113.60");

        await SendAsync(Limit - 1, () => client.PostAsJsonAsync("/auth/accept-invitation", new AcceptInvitationRequest("token-inventado", TestApi.Password)));
        Assert.NotEqual(HttpStatusCode.TooManyRequests,
            (await client.SendCreateAccountAsync(new CreateAccountRequest("Límite: alta", null, TestApi.UniqueEmail("admin")), adminKey: "clave-equivocada")).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await client.SendCreateAccountAsync(new CreateAccountRequest("Límite: alta", null, TestApi.UniqueEmail("admin")))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await client.PostAsJsonAsync("/auth/accept-invitation", new AcceptInvitationRequest("token-inventado", TestApi.Password))).StatusCode);
    }

    [Fact]
    public async Task Health_IsNeverLimited()
    {
        await using var app = LimitedApi();
        var client = FromIp(app, "203.0.113.70");

        var codes = await SendAsync(Limit * 3, () => client.GetAsync("/health/live"));

        Assert.All(codes, c => Assert.Equal(HttpStatusCode.OK, c));
    }

    [Fact]
    public async Task Rejection_LogsTheLimitAndKeyIdButNeverTheKey_AndCountsTheMetric()
    {
        await using var app = LimitedApi();
        var account = await factory.CreateClient().CreateAccountAsync("Límite: log");
        var api = WithKey(app, account.ApiKey);
        using var rejections = new MetricCollector<long>(
            app.Services.GetRequiredService<IMeterFactory>(), CrmMetrics.MeterName, "crm.ratelimit.rejections");

        await SendAsync(Limit + 1, () => api.GetAsync("/api/me"));
        await SendAsync(Limit + 1, () => FromIp(app, "203.0.113.80").PostAsJsonAsync(
            "/auth/login", new LoginRequest(TestApi.UniqueEmail(), WrongPassword)));

        var logs = app.Events("RateLimited");
        var byKey = Assert.Single(logs, r => r.State("Limit") == "apikey");
        Assert.Equal(LogLevel.Warning, byKey.Level);
        Assert.Equal(account.AccountId.ToString(), byKey.State("AccountId"));
        Assert.False(string.IsNullOrEmpty(byKey.State("ApiKeyId")));
        Assert.Equal("/api/me", byKey.State("Path"));
        var byIp = Assert.Single(logs, r => r.State("Limit") == "anonymous_ip");
        Assert.Equal("203.0.113.80", byIp.State("ClientIp"));
        Assert.DoesNotContain(account.ApiKey, app.AllText());

        var tags = rejections.GetMeasurementSnapshot().Select(m => (string?)m.Tags["limit"]).Order().ToList();
        Assert.Equal(["anonymous_ip", "apikey"], tags);
    }

    [Fact]
    public async Task OpenApi_DocumentsThe429OnEveryApiOperationAndOnTheAnonymousRoutes()
    {
        var json = await factory.CreateClient().GetStringAsync("/openapi/v1.json");
        var paths = JsonDocument.Parse(json).RootElement.GetProperty("paths");

        foreach (var path in paths.EnumerateObject())
        {
            var limited = path.Name.StartsWith("/api", StringComparison.Ordinal)
                          || path.Name is "/auth/login" or "/auth/accept-invitation" or "/admin/accounts";
            if (!limited)
                continue;

            foreach (var operation in path.Value.EnumerateObject())
                Assert.True(operation.Value.GetProperty("responses").TryGetProperty("429", out _),
                    $"{operation.Name.ToUpperInvariant()} {path.Name} no documenta el 429");
        }
    }
}
