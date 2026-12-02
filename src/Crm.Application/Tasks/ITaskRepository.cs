using Crm.Domain;

namespace Crm.Application;

public interface ITaskRepository
{
    void Add(CrmTask task);
    Task<CrmTask?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<(IReadOnlyList<CrmTask> Items, int Total)> ListAsync(
        long? customerId, CrmTaskStatus? status, Paging paging, CancellationToken cancellationToken = default);
}
