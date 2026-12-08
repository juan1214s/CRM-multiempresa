using Crm.Domain;
using Microsoft.Extensions.Logging;

namespace Crm.Application;

public sealed class WebhookService(
    IWebhookSubscriptionRepository subscriptions,
    IWebhookDeliveryRepository deliveries,
    IUnitOfWork unitOfWork,
    ICurrentAccount currentAccount,
    ICurrentUser currentUser,
    ILogger<WebhookService> logger)
{
    public const int DefaultTake = 50;
    public const int MaxTake = 200;

    public async Task<CreatedSubscriptionResponse> CreateSubscriptionAsync(CreateSubscriptionRequest request, CancellationToken cancellationToken = default)
    {
        var subscription = WebhookSubscription.Create(currentAccount.AccountId, request.Url, request.EventTypes);
        subscriptions.Add(subscription);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        AppLog.WebhookSubscriptionCreated(logger, subscription.Id, AppLog.HostOf(subscription.Url),
            string.Join(",", subscription.EventTypes), currentUser.UserId, currentAccount.AccountId);
        return new CreatedSubscriptionResponse(subscription.Id, subscription.Url, subscription.EventTypes, subscription.Secret, subscription.CreatedAt);
    }

    public async Task<IReadOnlyList<SubscriptionResponse>> ListSubscriptionsAsync(CancellationToken cancellationToken = default) =>
        (await subscriptions.ListAsync(cancellationToken))
            .Select(s => new SubscriptionResponse(s.Id, s.Url, s.EventTypes, s.Active, s.CreatedAt))
            .ToList();

    public async Task DeactivateAsync(long id, CancellationToken cancellationToken = default)
    {
        var subscription = await subscriptions.GetByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException($"No existe la suscripción {id}.");
        subscription.Deactivate();
        await unitOfWork.SaveChangesAsync(cancellationToken);
        AppLog.WebhookSubscriptionDeactivated(logger, subscription.Id, AppLog.HostOf(subscription.Url),
            currentUser.UserId, currentAccount.AccountId);
    }

    public async Task<IReadOnlyList<DeliveryResponse>> ListDeliveriesAsync(DeliverySearchRequest search, CancellationToken cancellationToken = default)
    {
        WebhookDeliveryStatus? status = string.IsNullOrWhiteSpace(search.Status)
            ? null
            : EnumText.Parse<WebhookDeliveryStatus>(search.Status, "El estado debe ser pending, delivered o failed.");
        var take = Math.Clamp(search.Take ?? DefaultTake, 1, MaxTake);

        return (await deliveries.ListAsync(status, take, cancellationToken))
            .Select(d => new DeliveryResponse(
                d.Id, d.EventId, d.Event.Type, d.SubscriptionId, EnumText.ToText(d.Status), d.Attempt,
                d.ResponseCode, d.ResponseBody, d.AttemptedAt, d.NextRetryAt, d.CreatedAt))
            .ToList();
    }
}
