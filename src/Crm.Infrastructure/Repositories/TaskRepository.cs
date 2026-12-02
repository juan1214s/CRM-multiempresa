using Crm.Application;
using Crm.Domain;
using Microsoft.EntityFrameworkCore;

namespace Crm.Infrastructure;

internal sealed class TaskRepository(CrmDbContext db) : ITaskRepository
{
    public void Add(CrmTask task) => db.Tasks.Add(task);

    public Task<CrmTask?> GetByIdAsync(long id, CancellationToken cancellationToken = default) =>
        db.Tasks.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

    public async Task<(IReadOnlyList<CrmTask> Items, int Total)> ListAsync(
        long? customerId, CrmTaskStatus? status, Paging paging, CancellationToken cancellationToken = default)
    {
        var query = db.Tasks.AsNoTracking();
        if (customerId is not null)
            query = query.Where(t => t.CustomerId == customerId);
        if (status is not null)
            query = query.Where(t => t.Status == status);

        var total = await query.CountAsync(cancellationToken);
        // Primero lo que vence antes; las tareas sin fecha al final. Coincide con el índice
        // (account_id, status, due_at) del esquema.
        var items = await query
            .OrderBy(t => t.DueAt == null).ThenBy(t => t.DueAt).ThenBy(t => t.Id)
            .Skip(paging.Skip).Take(paging.PageSize)
            .ToListAsync(cancellationToken);
        return (items, total);
    }
}
