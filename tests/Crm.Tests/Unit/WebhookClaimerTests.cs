using Crm.Application;

namespace Crm.Tests;

public class WebhookClaimerTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-01T12:00:00Z");

    [Fact]
    public async Task ClaimedIds_GoToTheQueueWithTheLease()
    {
        var (first, _) = WebhookDelivererTests.NewDelivery();
        var (second, _) = WebhookDelivererTests.NewDelivery();
        var repository = new WebhookDelivererTests.FakeDeliveryRepository([first, second]);
        var queue = new FakeQueue();

        var claimed = await new WebhookClaimer(repository, queue, new WebhookDelivererTests.FixedClock(Now))
            .ClaimAndEnqueueAsync(10, TimeSpan.FromMinutes(5));

        Assert.Equal(2, claimed);
        Assert.Equal([first.Id, second.Id], Assert.Single(queue.Batches));
        Assert.Equal((Now, 10, TimeSpan.FromMinutes(5)), Assert.Single(repository.Claims));
    }

    [Fact]
    public async Task BatchSize_LimitsWhatIsClaimed()
    {
        var (first, _) = WebhookDelivererTests.NewDelivery();
        var (second, _) = WebhookDelivererTests.NewDelivery();
        var queue = new FakeQueue();

        var claimed = await new WebhookClaimer(new WebhookDelivererTests.FakeDeliveryRepository([first, second]), queue,
            new WebhookDelivererTests.FixedClock(Now)).ClaimAndEnqueueAsync(1, TimeSpan.FromMinutes(5));

        Assert.Equal(1, claimed);
        Assert.Single(Assert.Single(queue.Batches));
    }

    [Fact]
    public async Task NothingDue_DoesNotTouchTheQueue()
    {
        var queue = new FakeQueue();

        var claimed = await new WebhookClaimer(new WebhookDelivererTests.FakeDeliveryRepository([]), queue,
            new WebhookDelivererTests.FixedClock(Now)).ClaimAndEnqueueAsync(10, TimeSpan.FromMinutes(5));

        Assert.Equal(0, claimed);
        Assert.Empty(queue.Batches);
    }

    private sealed class FakeQueue : IWebhookQueue
    {
        public List<IReadOnlyList<long>> Batches { get; } = [];

        public Task EnqueueAsync(IReadOnlyList<long> deliveryIds, CancellationToken cancellationToken = default)
        {
            Batches.Add(deliveryIds);
            return Task.CompletedTask;
        }
    }
}
