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

// Filtros por un solo dato del cliente, para buscar órdenes por quién compró. Parciales y sin
// distinguir mayúsculas, como CustomerTextSpecification.

public sealed class CustomerFirstNameSpecification(string firstName) : Specification<Customer>
{
    private readonly string _text = SearchText.Contains(firstName, "firstName");

    public override Expression<Func<Customer, bool>> ToExpression()
    {
        var text = _text;
        return c => c.FirstName != null && c.FirstName.ToLower().Contains(text);
    }
}

public sealed class CustomerLastNameSpecification(string lastName, string field = "lastName") : Specification<Customer>
{
    private readonly string _text = SearchText.Contains(lastName, field);

    public override Expression<Func<Customer, bool>> ToExpression()
    {
        var text = _text;
        return c => c.LastName != null && c.LastName.ToLower().Contains(text);
    }
}

// El email ya se guarda en minúsculas: no hace falta ToLower sobre la columna.
public sealed class CustomerEmailSpecification(string email, string field = "email") : Specification<Customer>
{
    private readonly string _text = SearchText.Contains(email, field);

    public override Expression<Func<Customer, bool>> ToExpression()
    {
        var text = _text;
        return c => c.Email.Contains(text);
    }
}

// Compara solo los dígitos de los dos lados: el teléfono se guarda tal como lo escribió la tienda
// ("+57 300-123-4567") y se busca como lo recuerda quien busca ("300 123").
// Npgsql traduce Regex.Replace a regexp_replace(phone, '[^0-9]', '', 'g').
public sealed class CustomerPhoneSpecification(string phone) : Specification<Customer>
{
    private readonly string _digits = SearchText.Digits(phone, "phone");

    public override Expression<Func<Customer, bool>> ToExpression()
    {
        var digits = _digits;
        return c => c.Phone != null && System.Text.RegularExpressions.Regex.Replace(c.Phone, "[^0-9]", "").Contains(digits);
    }
}
