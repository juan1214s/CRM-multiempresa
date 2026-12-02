using Crm.Application;
using Crm.Domain;
using Microsoft.EntityFrameworkCore;

namespace Crm.Infrastructure;

internal sealed class WebhookSubscriptionRepository(CrmDbContext db) : IWebhookSubscriptionRepository
{
    public void Add(WebhookSubscription subscription) => db.WebhookSubscriptions.Add(subscription);

    public Task<WebhookSubscription?> GetByIdAsync(long id, CancellationToken cancellationToken = default) =>
        db.WebhookSubscriptions.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

    public async Task<IReadOnlyList<WebhookSubscription>> ListAsync(CancellationToken cancellationToken = default) =>
        await db.WebhookSubscriptions.AsNoTracking().OrderBy(s => s.Id).ToListAsync(cancellationToken);
}

internal sealed class WebhookDeliveryRepository(CrmDbContext db) : IWebhookDeliveryRepository
{
    public async Task<IReadOnlyList<WebhookDelivery>> ListAsync(
        WebhookDeliveryStatus? status, int take, CancellationToken cancellationToken = default)
    {
        var query = db.WebhookDeliveries.AsNoTracking().Include(d => d.Event).AsQueryable();
        if (status is not null)
            query = query.Where(d => d.Status == status);
        return await query.OrderByDescending(d => d.Id).Take(take).ToListAsync(cancellationToken);
    }

    // IgnoreQueryFilters: el despachador no tiene cuenta actual y debe ver las entregas de todas.
    // El filtro de suscripción activa sí se escribe a mano, porque es una regla y no aislamiento.
    public async Task<IReadOnlyList<WebhookDelivery>> GetDueAsync(
        DateTimeOffset now, int batchSize, CancellationToken cancellationToken = default) =>
        await db.WebhookDeliveries
            .IgnoreQueryFilters()
            .Include(d => d.Event)
            .Include(d => d.Subscription)
            .Where(d => d.Status == WebhookDeliveryStatus.Pending && d.NextRetryAt <= now && d.Subscription.Active)
            .OrderBy(d => d.NextRetryAt).ThenBy(d => d.Id)
            .Take(batchSize)
            .ToListAsync(cancellationToken);
}
