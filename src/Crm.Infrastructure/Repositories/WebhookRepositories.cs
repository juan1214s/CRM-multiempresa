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

    // Una sola sentencia: elige las entregas que tocan, las bloquea saltándose las que otro proceso tiene
    // tomadas en ese instante (SKIP LOCKED) y les pone la reserva. Dos procesos que reclaman a la vez reciben
    // conjuntos distintos, y no queda una transacción abierta mientras se envía (los envíos tardan segundos).
    // Sin filtro de cuenta: reclamar es un proceso del sistema y ve las entregas de todas las empresas.
    // El filtro de suscripción activa sí va, porque es una regla y no aislamiento.
    public async Task<IReadOnlyList<long>> ClaimDueAsync(
        DateTimeOffset now, int batchSize, TimeSpan lease, CancellationToken cancellationToken = default)
    {
        var lockedUntil = now + lease;
        return await db.Database.SqlQuery<long>($"""
            UPDATE webhook_deliveries AS d
            SET locked_until = {lockedUntil}
            WHERE d.id IN (
                SELECT due.id
                FROM webhook_deliveries AS due
                JOIN webhook_subscriptions AS s ON s.id = due.subscription_id
                WHERE due.status = 'pending'
                  AND due.next_retry_at <= {now}
                  AND (due.locked_until IS NULL OR due.locked_until <= {now})
                  AND s.active
                ORDER BY due.next_retry_at, due.id
                LIMIT {batchSize}
                FOR UPDATE OF due SKIP LOCKED)
            RETURNING d.id AS "Value"
            """).ToListAsync(cancellationToken);
    }

    // IgnoreQueryFilters: quien entrega no tiene cuenta actual. La entrega trae su evento y su suscripción,
    // y la cuenta sale de ellos, nunca de una petición.
    public Task<WebhookDelivery?> GetForDeliveryAsync(long id, CancellationToken cancellationToken = default) =>
        db.WebhookDeliveries
            .IgnoreQueryFilters()
            .Include(d => d.Event)
            .Include(d => d.Subscription)
            .FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
}
