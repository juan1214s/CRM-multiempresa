using Crm.Domain;

namespace Crm.Tests;

public class WebhookDomainTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-01T12:00:00Z");

    private static WebhookSubscription Subscription(params string[] types) =>
        WebhookSubscription.Create(1, "https://tienda.ejemplo.com/hooks", types);

    private static WebhookDelivery NewDelivery() =>
        WebhookDelivery.Create(TimelineEvent.Create(1, 10, "customer.created", "{}"), Subscription("*"), Now);

    [Fact]
    public void Subscription_GeneratesSecretWithPrefix()
    {
        var first = Subscription("*");
        var second = Subscription("*");

        Assert.StartsWith("whsec_", first.Secret);
        Assert.NotEqual(first.Secret, second.Secret);
        Assert.True(first.Active);
    }

    [Fact]
    public void Subscription_MatchesListedTypesOrStar()
    {
        var specific = Subscription("customer.created", "ORDER.CREATED");
        var all = Subscription("*");

        Assert.True(specific.Matches("customer.created"));
        Assert.True(specific.Matches("order.created"));
        Assert.False(specific.Matches("customer.deleted"));
        Assert.True(all.Matches("task.completed"));
    }

    [Fact]
    public void InactiveSubscription_MatchesNothing()
    {
        var subscription = Subscription("*");

        subscription.Deactivate();

        Assert.False(subscription.Matches("customer.created"));
    }

    [Theory]
    [InlineData("http://tienda.ejemplo.com/hooks")]
    [InlineData("ftp://tienda.ejemplo.com")]
    [InlineData("/hooks")]
    [InlineData("no es una url")]
    [InlineData("")]
    public void Subscription_RejectsInvalidUrl(string url)
    {
        Assert.Throws<DomainException>(() => WebhookSubscription.Create(1, url, ["*"]));
    }

    [Fact]
    public void Subscription_RejectsEmptyOrMalformedEventTypes()
    {
        Assert.Throws<DomainException>(() => WebhookSubscription.Create(1, "https://x.com", []));
        Assert.Throws<DomainException>(() => WebhookSubscription.Create(1, "https://x.com", null));
        Assert.Throws<DomainException>(() => WebhookSubscription.Create(1, "https://x.com", ["customer"]));
        Assert.Throws<DomainException>(() => WebhookSubscription.Create(1, "https://x.com", ["customer.*"]));
    }

    [Fact]
    public void Delivery_RejectsEventAndSubscriptionFromDifferentAccounts()
    {
        var otherAccountEvent = TimelineEvent.Create(2, 10, "customer.created", "{}");

        Assert.Throws<DomainException>(() => WebhookDelivery.Create(otherAccountEvent, Subscription("*"), Now));
    }

    [Fact]
    public void Delivery_StartsPendingAndDueNow()
    {
        var delivery = NewDelivery();

        Assert.Equal(WebhookDeliveryStatus.Pending, delivery.Status);
        Assert.Equal(0, delivery.Attempt);
        Assert.Equal(Now, delivery.NextRetryAt);
    }

    [Fact]
    public void Delivery_RetriesWithGrowingDelaysAndFailsAfterSixAttempts()
    {
        var delivery = NewDelivery();
        TimeSpan[] expected =
        [
            TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30),
            TimeSpan.FromHours(2), TimeSpan.FromHours(12)
        ];

        for (var i = 0; i < expected.Length; i++)
        {
            delivery.MarkFailed(500, "error", Now);
            Assert.Equal(WebhookDeliveryStatus.Pending, delivery.Status);
            Assert.Equal(Now + expected[i], delivery.NextRetryAt);
        }

        delivery.MarkFailed(500, "error", Now);

        Assert.Equal(6, delivery.Attempt);
        Assert.Equal(WebhookDeliveryStatus.Failed, delivery.Status);
        Assert.Null(delivery.NextRetryAt);
        Assert.Throws<DomainException>(() => delivery.MarkFailed(500, null, Now));
    }

    [Fact]
    public void Delivery_MarkDelivered_StopsRetries()
    {
        var delivery = NewDelivery();
        delivery.MarkFailed(503, null, Now);

        delivery.MarkDelivered(200, "ok", Now.AddMinutes(1));

        Assert.Equal(WebhookDeliveryStatus.Delivered, delivery.Status);
        Assert.Equal(2, delivery.Attempt);
        Assert.Equal(200, delivery.ResponseCode);
        Assert.Null(delivery.NextRetryAt);
        Assert.Throws<DomainException>(() => delivery.MarkDelivered(200, null, Now));
    }

    [Fact]
    public void Delivery_TruncatesLongResponseBody()
    {
        var delivery = NewDelivery();

        delivery.MarkFailed(500, new string('x', 2000), Now);

        Assert.Equal(WebhookDelivery.ResponseBodyMaxLength, delivery.ResponseBody!.Length);
    }
}
