using System.Linq.Expressions;

namespace Crm.Domain;

public sealed class CustomerTextSpecification : Specification<Customer>
{
    private readonly string _text;

    public CustomerTextSpecification(string text)
    {
        _text = text?.Trim().ToLowerInvariant() ?? "";
        if (_text.Length == 0)
            throw new DomainException("El texto de búsqueda no puede estar vacío.");
    }

    // El email ya está en minúsculas, así que solo nombre y apellido necesitan ToLower.
    public override Expression<Func<Customer, bool>> ToExpression()
    {
        var text = _text;
        return c => c.Email.Contains(text)
                    || (c.FirstName != null && c.FirstName.ToLower().Contains(text))
                    || (c.LastName != null && c.LastName.ToLower().Contains(text));
    }
}

public sealed class CustomerStatusSpecification(CustomerStatus status) : Specification<Customer>
{
    public override Expression<Func<Customer, bool>> ToExpression() => c => c.Status == status;
}

public sealed class CustomerTagSpecification : Specification<Customer>
{
    private readonly string _tagName;

    public CustomerTagSpecification(string tagName) => _tagName = Tag.NormalizeName(tagName);

    public override Expression<Func<Customer, bool>> ToExpression()
    {
        var name = _tagName;
        return c => c.Tags.Any(ct => ct.Tag.Name == name);
    }
}
