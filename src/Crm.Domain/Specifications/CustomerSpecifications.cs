using System.Linq.Expressions;

namespace Crm.Domain;

// Con el mismo límite de largo que los demás filtros de texto (SearchText.ContainsMaxLength).
public sealed class CustomerTextSpecification(string text) : Specification<Customer>
{
    private readonly string _text = SearchText.Contains(text, "text");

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

// Filtros por un solo dato del cliente: los usan el listado de clientes y la búsqueda de órdenes
// por quién compró. Parciales y sin distinguir mayúsculas, como CustomerTextSpecification.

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

public sealed class CustomerIdSpecification(long id) : Specification<Customer>
{
    public override Expression<Func<Customer, bool>> ToExpression() => c => c.Id == id;
}

public sealed class CustomerMarketingConsentSpecification(bool consent) : Specification<Customer>
{
    public override Expression<Func<Customer, bool>> ToExpression() => c => c.MarketingConsent == consent;
}

public sealed class CustomerCreatedBetweenSpecification(DateTimeOffset? from, DateTimeOffset? to)
    : DateRangeSpecification<Customer>(from, to, "created")
{
    public override Expression<Func<Customer, bool>> ToExpression() => Range.Contains((Customer c) => c.CreatedAt);
}

// UpdatedAt cambia con cualquier cambio del cliente: perfil, etiquetas, tracking, consentimiento, direcciones.
public sealed class CustomerUpdatedBetweenSpecification(DateTimeOffset? from, DateTimeOffset? to)
    : DateRangeSpecification<Customer>(from, to, "updated")
{
    public override Expression<Func<Customer, bool>> ToExpression() => Range.Contains((Customer c) => c.UpdatedAt);
}

// La búsqueda rápida "id del cliente, email o apellido", la misma en el listado de clientes y en
// el de órdenes. Un id se devuelve aparte porque cada listado lo aplica a su propia columna
// (customers.id u orders.customer_id, que además tiene índice).
public sealed record CustomerQuickSearch(long? CustomerId, Specification<Customer>? Match)
{
    public static CustomerQuickSearch Parse(string q)
    {
        var text = q.Trim();
        // Un número demasiado largo para ser un id se busca como apellido y simplemente no encuentra nada.
        if (text.Length > 0 && text.All(char.IsAsciiDigit) && long.TryParse(text, out var id))
            return new CustomerQuickSearch(id, null);
        return text.Contains('@')
            ? new CustomerQuickSearch(null, new CustomerEmailSpecification(text, "q"))
            : new CustomerQuickSearch(null, new CustomerLastNameSpecification(text, "q"));
    }
}
