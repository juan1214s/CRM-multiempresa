namespace Crm.Domain;

// Solo nace a través de Customer.AddNote: así la nota y su evento siempre van juntos.
public sealed class CustomerNote : Entity
{
    public const int BodyMaxLength = 5000;
    public const int AuthorMaxLength = 100;

    private CustomerNote() { }

    public long CustomerId { get; private set; }
    public string Body { get; private set; } = null!;
    public string? Author { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    internal static CustomerNote Create(string body, string? author) => new()
    {
        Body = Text.Required(body, "body", BodyMaxLength),
        Author = Text.Optional(author, "author", AuthorMaxLength),
        CreatedAt = DateTimeOffset.UtcNow
    };
}
