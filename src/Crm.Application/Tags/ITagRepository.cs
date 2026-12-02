using Crm.Domain;

namespace Crm.Application;

public interface ITagRepository
{
    void Add(Tag tag);
    Task<Tag?> GetByNameAsync(string normalizedName, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Tag>> ListAsync(CancellationToken cancellationToken = default);
}
