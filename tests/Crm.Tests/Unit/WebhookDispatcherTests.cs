using System.Text.Json;
using Crm.Application;
using Crm.Domain;
using Crm.Infrastructure;

namespace Crm.Tests;

public class WebhookDispatcherTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-01T12:00:00Z");
    private readonly HmacWebhookSigner _signer = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FixedClock _clock = new(Now);

    [Fact]
    public async Task Success_MarksDeliveredWithVerifiableSignatureAndExpectedBody()
    {
        var (delivery, subscription) = NewDelivery();
        var sender = new FakeSender(_ => new WebhookSendResult(true, 202, "aceptado"));

        var processed = await Dispatcher(sender, delivery).DispatchDueAsync(10);

        Assert.Equal(1, processed);
        Assert.Equal(WebhookDeliveryStatus.Delivered, delivery.Status);
        Assert.Equal(202, delivery.ResponseCode);
        Assert.Equal(1, _unitOfWork.Saves);

        var sent = Assert.Single(sender.Requests);
        Assert.Equal(subscription.Url, sent.Url);
        Assert.Equal("X-Webhook-Signature", sent.SignatureHeaderName);
        Assert.True(_signer.Verify(subscription.Secret, sent.Body, sent.Signature, Now, TimeSpan.FromMinutes(5)));

        using var body = JsonDocument.Parse(sent.Body);
        Assert.Equal("customer.created", body.RootElement.GetProperty("type").GetString());
        Assert.Equal(7, body.RootElement.GetProperty("accountId").GetInt64());
        Assert.Equal("ana@correo.com", body.RootElement.GetProperty("data").GetProperty("email").GetString());
        Assert.True(body.RootElement.TryGetProperty("createdAt", out _));
        Assert.True(body.RootElement.TryGetProperty("id", out _));
    }

    [Fact]
    public async Task Failure_SchedulesRetry()
    {
        var (delivery, _) = NewDelivery();
        var sender = new FakeSender(_ => new WebhookSendResult(false, 500, "caído"));

        await Dispatcher(sender, delivery).DispatchDueAsync(10);

        Assert.Equal(WebhookDeliveryStatus.Pending, delivery.Status);
        Assert.Equal(1, delivery.Attempt);
        Assert.Equal(500, delivery.ResponseCode);
        Assert.Equal(Now.AddMinutes(1), delivery.NextRetryAt);
    }

    [Fact]
    public async Task SenderException_CountsAsFailedAttemptAndDoesNotStopTheBatch()
    {
        var (first, _) = NewDelivery();
        var (second, _) = NewDelivery();
        var calls = 0;
        var sender = new FakeSender(_ => ++calls == 1
            ? throw new HttpRequestException("timeout")
            : new WebhookSendResult(true, 200, null));

        var processed = await Dispatcher(sender, first, second).DispatchDueAsync(10);

        Assert.Equal(2, processed);
        Assert.Equal(WebhookDeliveryStatus.Pending, first.Status);
        Assert.Equal(1, first.Attempt);
        Assert.Equal("timeout", first.ResponseBody);
        Assert.Equal(WebhookDeliveryStatus.Delivered, second.Status);
    }

    [Fact]
    public async Task NothingDue_DoesNotSave()
    {
        var processed = await Dispatcher(new FakeSender(_ => throw new InvalidOperationException())).DispatchDueAsync(10);

        Assert.Equal(0, processed);
        Assert.Equal(0, _unitOfWork.Saves);
    }

    [Fact]
    public async Task LoggingSender_NeverMarksDeliveriesAsDelivered()
    {
        var (delivery, _) = NewDelivery();
        var sender = new LoggingWebhookSender(Microsoft.Extensions.Logging.Abstractions.NullLogger<LoggingWebhookSender>.Instance);

        await Dispatcher(sender, delivery).DispatchDueAsync(10);

        Assert.Equal(WebhookDeliveryStatus.Pending, delivery.Status);
        Assert.Equal(LoggingWebhookSender.NotSentMessage, delivery.ResponseBody);
    }

    private WebhookDispatcher Dispatcher(IWebhookSender sender, params WebhookDelivery[] due) =>
        new(new FakeDeliveryRepository(due), _signer, sender, _unitOfWork, _clock);

    private static (WebhookDelivery, WebhookSubscription) NewDelivery()
    {
        var subscription = WebhookSubscription.Create(7, "https://tienda.ejemplo.com/hooks", ["*"]);
        var timelineEvent = TimelineEvent.Create(7, 10, "customer.created", """{"email":"ana@correo.com"}""");
        return (WebhookDelivery.Create(timelineEvent, subscription, Now), subscription);
    }

    private sealed class FakeDeliveryRepository(IReadOnlyList<WebhookDelivery> due) : IWebhookDeliveryRepository
    {
        public Task<IReadOnlyList<WebhookDelivery>> ListAsync(WebhookDeliveryStatus? status, int take, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<WebhookDelivery>> GetDueAsync(DateTimeOffset now, int batchSize, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<WebhookDelivery>>(due.Take(batchSize).ToList());
    }

    private sealed class FakeSender(Func<WebhookRequest, WebhookSendResult> respond) : IWebhookSender
    {
        public List<WebhookRequest> Requests { get; } = [];

        public Task<WebhookSendResult> SendAsync(WebhookRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int Saves { get; private set; }

        public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            Saves++;
            return Task.CompletedTask;
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
