using System.Text.Json;
using Crm.Application;
using Crm.Domain;
using Crm.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace Crm.Tests;

public class WebhookDelivererTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-01T12:00:00Z");
    private readonly HmacWebhookSigner _signer = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeLogger<WebhookDeliverer> _logger = new();
    private readonly CrmMetrics _metrics;
    private readonly MetricCollector<long> _deliveries;
    private TimeProvider _clock = new FixedClock(Now);

    public WebhookDelivererTests()
    {
        var meterFactory = new ServiceCollection().AddMetrics().BuildServiceProvider().GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>();
        _metrics = new CrmMetrics(meterFactory);
        _deliveries = new MetricCollector<long>(meterFactory, CrmMetrics.MeterName, "crm.webhooks.deliveries");
    }

    [Fact]
    public async Task Success_MarksDeliveredWithVerifiableSignatureAndExpectedBody()
    {
        var (delivery, subscription) = NewDelivery();
        var sender = new FakeSender(_ => new WebhookSendResult(true, 202, "aceptado"));

        var attempted = await Deliverer(sender, delivery).DeliverAsync(delivery.Id);

        Assert.True(attempted);
        Assert.Equal(WebhookDeliveryStatus.Delivered, delivery.Status);
        Assert.Equal(202, delivery.ResponseCode);
        Assert.Equal(1, _unitOfWork.Saves);

        var sent = Assert.Single(sender.Requests);
        Assert.Equal(subscription.Url, sent.Url);
        Assert.Equal(delivery.EventId, sent.EventId);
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

        await Deliverer(sender, delivery).DeliverAsync(delivery.Id);

        Assert.Equal(WebhookDeliveryStatus.Pending, delivery.Status);
        Assert.Equal(1, delivery.Attempt);
        Assert.Equal(500, delivery.ResponseCode);
        Assert.Equal(Now.AddMinutes(1), delivery.NextRetryAt);
    }

    [Fact]
    public async Task SenderException_CountsAsFailedAttempt()
    {
        var (delivery, _) = NewDelivery();
        var sender = new FakeSender(_ => throw new HttpRequestException("timeout"));

        var attempted = await Deliverer(sender, delivery).DeliverAsync(delivery.Id);

        Assert.True(attempted);
        Assert.Equal(WebhookDeliveryStatus.Pending, delivery.Status);
        Assert.Equal(1, delivery.Attempt);
        Assert.Equal("timeout", delivery.ResponseBody);
        Assert.Equal(1, _unitOfWork.Saves);
    }

    // HttpClient avisa de un timeout con TaskCanceledException. Si no la canceló el proceso,
    // es un receptor lento: un intento fallido más, no una parada.
    [Fact]
    public async Task ReceiverTimeout_CountsAsFailedAttempt()
    {
        var (delivery, _) = NewDelivery();
        var sender = new FakeSender(_ => throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout"));

        await Deliverer(sender, delivery).DeliverAsync(delivery.Id);

        Assert.Equal(1, delivery.Attempt);
        Assert.Equal(WebhookDeliveryStatus.Pending, delivery.Status);
    }

    [Fact]
    public async Task ProcessCancellation_IsRespectedAndNothingIsSaved()
    {
        var (delivery, _) = NewDelivery();
        using var cancellation = new CancellationTokenSource();
        var sender = new FakeSender(_ =>
        {
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Deliverer(sender, delivery).DeliverAsync(delivery.Id, cancellation.Token));

        Assert.Equal(0, delivery.Attempt);
        Assert.Equal(0, _unitOfWork.Saves);
    }

    [Fact]
    public async Task UnknownDelivery_IsSkippedWithoutSending()
    {
        var sender = new FakeSender(_ => throw new InvalidOperationException("no debía enviarse"));

        var attempted = await Deliverer(sender).DeliverAsync(999);

        Assert.False(attempted);
        Assert.Empty(sender.Requests);
        Assert.Equal(0, _unitOfWork.Saves);
        Assert.Equal("WebhookDeliverySkipped", Assert.Single(_logger.Collector.GetSnapshot()).Id.Name);
    }

    // Un aviso repetido (SQS entrega al menos una vez) llega cuando la entrega ya se resolvió:
    // no se envía de nuevo ni gasta un intento.
    [Fact]
    public async Task AlreadyDelivered_IsSkippedWithoutSending()
    {
        var (delivery, _) = NewDelivery();
        var sender = new FakeSender(_ => new WebhookSendResult(true, 200, null));
        var deliverer = Deliverer(sender, delivery);
        await deliverer.DeliverAsync(delivery.Id);

        var attempted = await deliverer.DeliverAsync(delivery.Id);

        Assert.False(attempted);
        Assert.Single(sender.Requests);
        Assert.Equal(1, delivery.Attempt);
    }

    [Fact]
    public async Task RetryNotDueYet_IsSkippedWithoutSending()
    {
        var (delivery, _) = NewDelivery();
        var sender = new FakeSender(_ => new WebhookSendResult(false, 500, null));
        var deliverer = Deliverer(sender, delivery);
        await deliverer.DeliverAsync(delivery.Id);

        var attempted = await deliverer.DeliverAsync(delivery.Id);

        Assert.False(attempted);
        Assert.Single(sender.Requests);
        Assert.Equal(1, delivery.Attempt);
    }

    [Fact]
    public async Task DeactivatedSubscription_IsSkippedWithoutSending()
    {
        var (delivery, subscription) = NewDelivery();
        subscription.Deactivate();
        var sender = new FakeSender(_ => new WebhookSendResult(true, 200, null));

        var attempted = await Deliverer(sender, delivery).DeliverAsync(delivery.Id);

        Assert.False(attempted);
        Assert.Empty(sender.Requests);
    }

    [Fact]
    public async Task BlockedDestination_IsASecurityLogAndAFailedAttempt()
    {
        var (delivery, _) = NewDelivery();
        var sender = new FakeSender(_ => throw new WebhookDestinationBlockedException("tienda.ejemplo.com", "loopback"));

        await Deliverer(sender, delivery).DeliverAsync(delivery.Id);

        Assert.Equal(1, delivery.Attempt);
        Assert.Equal(WebhookDeliveryStatus.Pending, delivery.Status);
        Assert.StartsWith("Destino bloqueado", delivery.ResponseBody);
        var blocked = Assert.Single(_logger.Collector.GetSnapshot(), r => r.Id.Name == "WebhookDestinationBlocked");
        Assert.Equal(LogLevel.Warning, blocked.Level);
        Assert.Equal("loopback", blocked.GetStructuredStateValue("Reason"));
        Assert.Equal("tienda.ejemplo.com", blocked.GetStructuredStateValue("TargetHost"));
        Assert.DoesNotContain("/hooks", LogText());
    }

    // Otro proceso guardó su resultado para la misma entrega mientras esta se enviaba:
    // el suyo se respeta y aquí no se registra un segundo resultado.
    [Fact]
    public async Task ConcurrencyConflictOnSave_IsSkippedAndNotCounted()
    {
        var (delivery, _) = NewDelivery();
        _unitOfWork.FailWith = new ConflictException("Otro proceso cambió el registro al mismo tiempo.");

        var attempted = await Deliverer(new FakeSender(_ => new WebhookSendResult(true, 200, null)), delivery).DeliverAsync(delivery.Id);

        Assert.True(attempted);
        Assert.Contains(_logger.Collector.GetSnapshot(), r => r.Id.Name == "WebhookDeliverySkipped");
        Assert.DoesNotContain(_logger.Collector.GetSnapshot(), r => r.Id.Name == "WebhookDelivered");
        Assert.Empty(_deliveries.GetMeasurementSnapshot());
    }

    [Fact]
    public async Task Success_LogsAndCountsTheDeliveryWithoutTheBody()
    {
        var (delivery, _) = NewDelivery();

        await Deliverer(new FakeSender(_ => new WebhookSendResult(true, 202, null)), delivery).DeliverAsync(delivery.Id);

        var log = Assert.Single(_logger.Collector.GetSnapshot());
        Assert.Equal("WebhookDelivered", log.Id.Name);
        Assert.Equal("tienda.ejemplo.com", log.GetStructuredStateValue("TargetHost"));
        Assert.Equal("7", log.GetStructuredStateValue("AccountId"));
        Assert.Equal("202", log.GetStructuredStateValue("ResponseCode"));
        Assert.DoesNotContain("ana@correo.com", LogText());
        Assert.DoesNotContain("/hooks", LogText());
        AssertCounted("delivered");
    }

    [Fact]
    public async Task Failure_LogsAWarningWithTheNextRetry()
    {
        var (delivery, _) = NewDelivery();

        await Deliverer(new FakeSender(_ => new WebhookSendResult(false, 500, "caído")), delivery).DeliverAsync(delivery.Id);

        var log = Assert.Single(_logger.Collector.GetSnapshot());
        Assert.Equal("WebhookFailed", log.Id.Name);
        Assert.Equal(LogLevel.Warning, log.Level);
        Assert.Equal("1", log.GetStructuredStateValue("Attempt"));
        Assert.False(string.IsNullOrEmpty(log.GetStructuredStateValue("NextRetryAt")));
        AssertCounted("retrying");
    }

    [Fact]
    public async Task SenderException_IsLoggedWithTheException()
    {
        var (delivery, _) = NewDelivery();

        await Deliverer(new FakeSender(_ => throw new HttpRequestException("timeout del receptor")), delivery).DeliverAsync(delivery.Id);

        var error = Assert.Single(_logger.Collector.GetSnapshot(), r => r.Id.Name == "WebhookSenderError");
        Assert.IsType<HttpRequestException>(error.Exception);
        Assert.Contains(_logger.Collector.GetSnapshot(), r => r.Id.Name == "WebhookFailed");
    }

    [Fact]
    public async Task LastAttempt_IsAnErrorAndCountsAsExhausted()
    {
        var (delivery, _) = NewDelivery();
        var clock = new MovableClock(Now);
        _clock = clock;
        var deliverer = Deliverer(new FakeSender(_ => new WebhookSendResult(false, 503, null)), delivery);

        for (var i = 0; i < WebhookDelivery.MaxAttempts; i++)
        {
            await deliverer.DeliverAsync(delivery.Id);
            if (delivery.NextRetryAt is { } next)
                clock.Now = next;
        }

        Assert.Equal(WebhookDeliveryStatus.Failed, delivery.Status);
        var last = _logger.Collector.LatestRecord;
        Assert.Equal("WebhookExhausted", last.Id.Name);
        Assert.Equal(LogLevel.Error, last.Level);
        Assert.Equal(WebhookDelivery.MaxAttempts.ToString(), last.GetStructuredStateValue("Attempt"));
        Assert.Equal(1, _deliveries.GetMeasurementSnapshot().Count(m => (string?)m.Tags["result"] == "exhausted"));
    }

    private void AssertCounted(string result)
    {
        var measurement = Assert.Single(_deliveries.GetMeasurementSnapshot());
        Assert.Equal(1, measurement.Value);
        Assert.Equal(result, measurement.Tags["result"]);
    }

    private string LogText() => string.Join("\n", _logger.Collector.GetSnapshot().Select(r => $"{r.Message} {r.Exception}"));

    private WebhookDeliverer Deliverer(IWebhookSender sender, params WebhookDelivery[] deliveries) =>
        new(new FakeDeliveryRepository(deliveries), _signer, sender, _unitOfWork, _clock, _metrics, _logger);

    private static long _nextId = 1;

    internal static (WebhookDelivery, WebhookSubscription) NewDelivery()
    {
        var subscription = WebhookSubscription.Create(7, "https://tienda.ejemplo.com/hooks", ["*"]);
        var timelineEvent = TimelineEvent.Create(7, 10, "customer.created", """{"email":"ana@correo.com"}""");
        var delivery = WebhookDelivery.Create(timelineEvent, subscription, Now);
        // En memoria no hay base que asigne el id: se pone a mano para buscarla por id como en producción.
        typeof(Entity).GetProperty(nameof(Entity.Id))!.SetValue(delivery, Interlocked.Increment(ref _nextId));
        return (delivery, subscription);
    }

    internal sealed class FakeDeliveryRepository(IReadOnlyList<WebhookDelivery> deliveries) : IWebhookDeliveryRepository
    {
        public List<(DateTimeOffset Now, int BatchSize, TimeSpan Lease)> Claims { get; } = [];

        public Task<IReadOnlyList<WebhookDelivery>> ListAsync(WebhookDeliveryStatus? status, int take, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<long>> ClaimDueAsync(DateTimeOffset now, int batchSize, TimeSpan lease, CancellationToken cancellationToken = default)
        {
            Claims.Add((now, batchSize, lease));
            return Task.FromResult<IReadOnlyList<long>>(deliveries.Where(d => d.IsDue(now)).Take(batchSize).Select(d => d.Id).ToList());
        }

        public Task<WebhookDelivery?> GetForDeliveryAsync(long id, CancellationToken cancellationToken = default) =>
            Task.FromResult(deliveries.FirstOrDefault(d => d.Id == id));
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
        public Exception? FailWith { get; set; }

        public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (FailWith is not null)
                throw FailWith;
            Saves++;
            return Task.CompletedTask;
        }
    }

    internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class MovableClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
