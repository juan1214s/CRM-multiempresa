using Crm.Application;
using Crm.Domain;
using Microsoft.EntityFrameworkCore;

namespace Crm.Infrastructure;

internal sealed class TagRepository(CrmDbContext db) : ITagRepository
{
    public void Add(Tag tag) => db.Tags.Add(tag);

    public Task<Tag?> GetByNameAsync(string normalizedName, CancellationToken cancellationToken = default) =>
        db.Tags.FirstOrDefaultAsync(t => t.Name == normalizedName, cancellationToken);

    public async Task<IReadOnlyList<Tag>> ListAsync(CancellationToken cancellationToken = default) =>
        await db.Tags.AsNoTracking().OrderBy(t => t.Name).ToListAsync(cancellationToken);
}
