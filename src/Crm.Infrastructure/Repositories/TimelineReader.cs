using Crm.Application;
using Crm.Domain;
using Microsoft.EntityFrameworkCore;

namespace Crm.Infrastructure;

internal sealed class TimelineReader(CrmDbContext db) : ITimelineReader
{
    public async Task<(IReadOnlyList<TimelineEvent> Items, int Total)> GetForCustomerAsync(
        long customerId, Paging paging, CancellationToken cancellationToken = default)
    {
        var query = db.Events.AsNoTracking().Where(e => e.CustomerId == customerId);
        var total = await query.CountAsync(cancellationToken);
        // Los eventos de un mismo guardado comparten casi el mismo instante:
        // el Id desempata y respeta el orden en que ocurrieron.
        var items = await query
            .OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id)
            .Skip(paging.Skip).Take(paging.PageSize)
            .ToListAsync(cancellationToken);
        return (items, total);
    }
}
