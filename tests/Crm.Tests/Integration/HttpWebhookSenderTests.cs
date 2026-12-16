using System.Collections.Concurrent;
using Crm.Application;
using Crm.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Crm.Tests;

// El sender contra un receptor de verdad (Kestrel en 127.0.0.1). El receptor está en loopback y sin TLS, así
// que estas pruebas usan WebhookEgressPolicy.ForLocalTests; las del bloqueo usan la política real.
public sealed class HttpWebhookSenderTests : IAsyncLifetime
{
    private WebApplication _receiver = null!;
    private string _baseUrl = null!;
    private readonly ConcurrentQueue<(string Path, IHeaderDictionary Headers, string Body)> _received = new();

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _receiver = builder.Build();

        _receiver.Use(async (context, next) =>
        {
            using var reader = new StreamReader(context.Request.Body);
            var headers = new HeaderDictionary(context.Request.Headers.ToDictionary(h => h.Key, h => h.Value));
            _received.Enqueue((context.Request.Path, headers, await reader.ReadToEndAsync()));
            await next();
        });
        _receiver.MapPost("/ok", () => Results.Text("recibido", statusCode: 202));
        _receiver.MapPost("/error", () => Results.Text("caído", statusCode: 500));
        _receiver.MapPost("/redirect", () => Results.Redirect("/target"));
        _receiver.MapPost("/target", () => Results.Ok());
        _receiver.MapGet("/target", () => Results.Ok());
        _receiver.MapPost("/slow", async (CancellationToken ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return Results.Ok();
        });
        _receiver.MapPost("/big", () => Results.Text(new string('x', 1_000_000)));

        await _receiver.StartAsync();
        _baseUrl = _receiver.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
    }

    public async Task DisposeAsync() => await _receiver.DisposeAsync();

    [Fact]
    public async Task Success_SendsSignedJsonWithIdHeaderAndUserAgent()
    {
        var result = await LocalSender().SendAsync(Request($"{_baseUrl}/ok"));

        Assert.True(result.Success);
        Assert.Equal(202, result.StatusCode);
        Assert.Equal("recibido", result.ResponseBody);

        var (_, headers, body) = Assert.Single(_received, r => r.Path == "/ok");
        Assert.Equal("""{"id":15,"type":"customer.created"}""", body);
        Assert.StartsWith("application/json", headers.ContentType.ToString());
        Assert.Equal("t=1,v1=abc", headers["X-Webhook-Signature"].ToString());
        Assert.Equal("15", headers[HttpWebhookSender.IdHeader].ToString());
        Assert.Equal(HttpWebhookSender.UserAgent, headers.UserAgent.ToString());
    }

    [Fact]
    public async Task ServerError_IsAFailureWithTheStatusAndBody()
    {
        var result = await LocalSender().SendAsync(Request($"{_baseUrl}/error"));

        Assert.False(result.Success);
        Assert.Equal(500, result.StatusCode);
        Assert.Equal("caído", result.ResponseBody);
    }

    // Una redirección podría llevar a una IP interna después de pasar la validación: no se sigue.
    [Fact]
    public async Task Redirect_IsNotFollowedAndCountsAsFailure()
    {
        var result = await LocalSender().SendAsync(Request($"{_baseUrl}/redirect"));

        Assert.False(result.Success);
        Assert.Equal(302, result.StatusCode);
        Assert.DoesNotContain(_received, r => r.Path == "/target");
    }

    [Fact]
    public async Task SlowReceiver_TimesOut()
    {
        var started = DateTime.UtcNow;

        var ex = await Assert.ThrowsAsync<TimeoutException>(() => LocalSender(timeoutSeconds: 1).SendAsync(Request($"{_baseUrl}/slow")));

        Assert.Contains("1 s", ex.Message);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task HugeResponse_IsCut()
    {
        var result = await LocalSender().SendAsync(Request($"{_baseUrl}/big"));

        Assert.True(result.Success);
        Assert.Equal(HttpWebhookSender.MaxResponseBytes, result.ResponseBody!.Length);
    }

    // Con la política real, ni siquiera se abre la conexión: el bloqueo ocurre antes, en el ConnectCallback.
    [Theory]
    [InlineData("https://127.0.0.1/hooks", "loopback")]
    [InlineData("https://localhost/hooks", "loopback")]
    [InlineData("https://[::1]/hooks", "loopback")]
    [InlineData("https://169.254.169.254/latest/meta-data/", "link-local (metadata de la nube)")]
    [InlineData("https://10.0.0.5/hooks", "red privada")]
    [InlineData("https://[::ffff:192.168.1.1]/hooks", "red privada")]
    public async Task InternalDestinations_AreBlockedWithTheRealPolicy(string url, string reason)
    {
        var ex = await Assert.ThrowsAsync<WebhookDestinationBlockedException>(() => RealSender().SendAsync(Request(url)));

        Assert.Equal(reason, ex.Reason);
    }

    [Fact]
    public async Task LocalReceiver_IsBlockedWithTheRealPolicy_AndReceivesNothing()
    {
        var url = $"{_baseUrl}/ok".Replace("http://", "https://");

        await Assert.ThrowsAsync<WebhookDestinationBlockedException>(() => RealSender().SendAsync(Request(url)));

        Assert.Empty(_received);
    }

    [Fact]
    public async Task Http_IsBlockedWithTheRealPolicy()
    {
        var ex = await Assert.ThrowsAsync<WebhookDestinationBlockedException>(() => RealSender().SendAsync(Request($"{_baseUrl}/ok")));

        Assert.Equal("solo se envía por https", ex.Reason);
        Assert.Empty(_received);
    }

    private static WebhookRequest Request(string url) =>
        new(1, 15, url, "customer.created", """{"id":15,"type":"customer.created"}""", "X-Webhook-Signature", "t=1,v1=abc");

    private static HttpWebhookSender LocalSender(int timeoutSeconds = 10) => Sender(WebhookEgressPolicy.ForLocalTests(), timeoutSeconds);

    private static HttpWebhookSender RealSender() => Sender(WebhookEgressPolicy.Default, 10);

    private static HttpWebhookSender Sender(WebhookEgressPolicy policy, int timeoutSeconds) =>
        new(new HttpClient(policy.CreateHandler()), policy, Options.Create(new WebhookOptions { TimeoutSeconds = timeoutSeconds }));
}
