using System.Linq.Expressions;

namespace Crm.Domain;

// Filtros del listado de órdenes. Cada uno valida su entrada al construirse: un filtro inválido
// es un 400 con un mensaje claro, no una consulta que no encuentra nada sin decir por qué.

public sealed class OrderCustomerIdSpecification(long customerId) : Specification<Order>
{
    public override Expression<Func<Order, bool>> ToExpression() => o => o.CustomerId == customerId;
}

public sealed class OrderStatusInSpecification : Specification<Order>
{
    private readonly OrderStatus[] _statuses;

    public OrderStatusInSpecification(IEnumerable<OrderStatus> statuses)
    {
        _statuses = statuses.Distinct().ToArray();
        if (_statuses.Length == 0)
            throw new DomainException("Indica al menos un estado.");
    }

    // Con un solo estado, una igualdad simple: así la consulta de siempre no cambia.
    public override Expression<Func<Order, bool>> ToExpression()
    {
        if (_statuses.Length == 1)
        {
            var single = _statuses[0];
            return o => o.Status == single;
        }

        var statuses = _statuses;
        return o => statuses.Contains(o.Status);
    }
}

// Rango [from, to): from incluido y to excluido. Así "del 1 al 8" y "del 8 al 15" no cuentan
// dos veces lo que pasó justo el 8 a las 00:00, y el front pide un día entero con [día, día + 1).
public abstract class OrderDateRangeSpecification : Specification<Order>
{
    protected OrderDateRangeSpecification(DateTimeOffset? from, DateTimeOffset? to, string field)
    {
        if (from is null && to is null)
            throw new DomainException($"Indica {field}From, {field}To o ambos.");
        if (from is not null && to is not null && from >= to)
            throw new DomainException($"{field}From debe ser anterior a {field}To.");

        // En UTC: Npgsql solo escribe timestamptz con offset 0, y las fechas se guardan en UTC.
        From = from?.ToUniversalTime();
        To = to?.ToUniversalTime();
    }

    protected DateTimeOffset? From { get; }
    protected DateTimeOffset? To { get; }

    // Una sola expresión con los dos extremos opcionales: el que falta se resuelve en el propio
    // árbol (null = sin límite), sin tener que componer dos lambdas.
    protected Expression<Func<Order, bool>> Between(Expression<Func<Order, DateTimeOffset>> date)
    {
        var parameter = date.Parameters[0];
        Expression body = Expression.Constant(true);
        if (From is { } from)
            body = Expression.AndAlso(body, Expression.GreaterThanOrEqual(date.Body, Expression.Constant(from)));
        if (To is { } to)
            body = Expression.AndAlso(body, Expression.LessThan(date.Body, Expression.Constant(to)));
        return Expression.Lambda<Func<Order, bool>>(body, parameter);
    }
}

public sealed class OrderPlacedBetweenSpecification(DateTimeOffset? from, DateTimeOffset? to)
    : OrderDateRangeSpecification(from, to, "placed")
{
    public override Expression<Func<Order, bool>> ToExpression() => Between(o => o.PlacedAt);
}

public sealed class OrderUpdatedBetweenSpecification(DateTimeOffset? from, DateTimeOffset? to)
    : OrderDateRangeSpecification(from, to, "updated")
{
    public override Expression<Func<Order, bool>> ToExpression() => Between(o => o.UpdatedAt);
}

// Exacto y no "contiene": el número de la tienda se copia y pega, y una coincidencia parcial
// ("SHOP-1" encontraría SHOP-10, SHOP-100…) confundiría más de lo que ayuda. Usa el índice único.
public sealed class OrderExternalIdSpecification : Specification<Order>
{
    private readonly string _externalId;

    public OrderExternalIdSpecification(string externalId) =>
        _externalId = SearchText.Exact(externalId, "externalId", Order.ExternalIdMaxLength);

    public override Expression<Func<Order, bool>> ToExpression()
    {
        var externalId = _externalId;
        return o => o.ExternalId == externalId;
    }
}

public sealed class OrderPaymentReferenceSpecification : Specification<Order>
{
    private readonly string _reference;

    public OrderPaymentReferenceSpecification(string reference) =>
        _reference = SearchText.Exact(reference, "paymentReference", Order.PaymentReferenceMaxLength);

    public override Expression<Func<Order, bool>> ToExpression()
    {
        var reference = _reference;
        return o => o.PaymentReference == reference;
    }
}
