using Crm.Domain;

namespace Crm.Application;

// Solo lectura: los eventos los escribe el DbContext al guardar, nunca un caso de uso.
public interface ITimelineReader
{
    Task<(IReadOnlyList<TimelineEvent> Items, int Total)> GetForCustomerAsync(
        long customerId, Paging paging, CancellationToken cancellationToken = default);
}
