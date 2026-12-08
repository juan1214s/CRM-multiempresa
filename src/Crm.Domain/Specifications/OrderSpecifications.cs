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

public sealed class OrderPlacedBetweenSpecification(DateTimeOffset? from, DateTimeOffset? to)
    : DateRangeSpecification<Order>(from, to, "placed")
{
    public override Expression<Func<Order, bool>> ToExpression() => Range.Contains((Order o) => o.PlacedAt);
}

public sealed class OrderUpdatedBetweenSpecification(DateTimeOffset? from, DateTimeOffset? to)
    : DateRangeSpecification<Order>(from, to, "updated")
{
    public override Expression<Func<Order, bool>> ToExpression() => Range.Contains((Order o) => o.UpdatedAt);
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
