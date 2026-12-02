using System.Linq.Expressions;
using Crm.Application;
using Crm.Domain;
using Microsoft.EntityFrameworkCore;

namespace Crm.Infrastructure;

internal sealed class OrderRepository(CrmDbContext db) : IOrderRepository
{
    // Escrito como comparaciones y no como CountsAsSpent.Contains(o.Status): así EF aplica
    // el conversor a texto a cada constante sin depender de cómo traduce un arreglo de enums.
    internal static readonly Expression<Func<Order, bool>> CountsAsSpent =
        o => o.Status == OrderStatus.Paid || o.Status == OrderStatus.Shipped || o.Status == OrderStatus.Delivered;

    public void Add(Order order) => db.Orders.Add(order);

    public Task<Order?> GetByIdAsync(long id, CancellationToken cancellationToken = default) =>
        db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    public Task<Order?> GetByExternalIdAsync(string externalId, CancellationToken cancellationToken = default) =>
        db.Orders.AsNoTracking().Include(o => o.Items).FirstOrDefaultAsync(o => o.ExternalId == externalId, cancellationToken);

    public async Task<(IReadOnlyList<Order> Items, int Total)> ListAsync(
        long? customerId, OrderStatus? status, Paging paging, CancellationToken cancellationToken = default)
    {
        var query = db.Orders.AsNoTracking();
        if (customerId is not null)
            query = query.Where(o => o.CustomerId == customerId);
        if (status is not null)
            query = query.Where(o => o.Status == status);

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(o => o.PlacedAt).ThenByDescending(o => o.Id)
            .Skip(paging.Skip).Take(paging.PageSize)
            .ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<CustomerOrderSummary> GetCustomerSummaryAsync(long customerId, CancellationToken cancellationToken = default)
    {
        var orders = db.Orders.Where(o => o.CustomerId == customerId);

        // Tres agregados en una sola ida a la base: COUNT, SUM con filtro y MAX.
        var summary = await orders
            .GroupBy(o => o.CustomerId)
            .Select(g => new
            {
                Count = g.Count(),
                Spent = g.AsQueryable().Where(CountsAsSpent).Sum(o => (decimal?)o.Total),
                Last = g.Max(o => (DateTimeOffset?)o.PlacedAt)
            })
            .FirstOrDefaultAsync(cancellationToken);

        return summary is null
            ? new CustomerOrderSummary(0, 0m, null)
            : new CustomerOrderSummary(summary.Count, summary.Spent ?? 0m, summary.Last);
    }
}
