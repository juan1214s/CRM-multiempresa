namespace Crm.Application;

public sealed class TagService(ITagRepository tags)
{
    public async Task<IReadOnlyList<TagResponse>> ListAsync(CancellationToken cancellationToken = default) =>
        (await tags.ListAsync(cancellationToken))
            .Select(t => new TagResponse(t.Id, t.Name, t.CreatedAt))
            .ToList();
}
