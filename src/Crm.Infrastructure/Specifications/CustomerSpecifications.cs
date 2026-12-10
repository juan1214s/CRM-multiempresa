using System.Linq.Expressions;
using System.Text.Json;
using Crm.Application;
using Crm.Domain;
using Microsoft.EntityFrameworkCore;

namespace Crm.Infrastructure;

// Se traduce a tracking_json @> '{"clave":"valor"}', que aprovecha el índice GIN jsonb_path_ops
// ix_customers_tracking (CustomerConfiguration). Solo funciona en una consulta a la base: IsSatisfiedBy en memoria lanzaría excepción.
public sealed class CustomerTrackingSpecification(string key, string value) : Specification<Customer>
{
    private readonly string _containedJson = JsonSerializer.Serialize(new Dictionary<string, string> { [key] = value });

    public override Expression<Func<Customer, bool>> ToExpression()
    {
        var json = _containedJson;
        return c => EF.Functions.JsonContains(c.TrackingJson, json);
    }
}

// Subconsulta correlacionada: por cada cliente, la suma de sus órdenes que cuentan como gasto.
// La razón de elegirla está en docs/decisiones.md. Un cliente sin compras gastó 0: entra con
// maxSpent y no con un minSpent mayor que 0.
public sealed class CustomerSpentBetweenSpecification(IQueryable<Order> orders, decimal? minSpent, decimal? maxSpent)
    : Specification<Customer>
{
    public override Expression<Func<Customer, bool>> ToExpression()
    {
        var source = orders;
        var countsAsSpent = OrderRepository.CountsAsSpent;
        Expression<Func<Customer, decimal>> spent =
            c => source.Where(o => o.CustomerId == c.Id).Where(countsAsSpent).Sum(o => (decimal?)o.Total) ?? 0m;

        // Solo los extremos presentes, como DateRange. Con los dos, Postgres calcula la suma dos veces
        // con el índice ix_orders_customer: barato frente a lo que cuesta complicar la consulta.
        Expression body = Expression.Constant(true);
        if (minSpent is { } min)
            body = Expression.AndAlso(body, Expression.GreaterThanOrEqual(spent.Body, Expression.Constant(min)));
        if (maxSpent is { } max)
            body = Expression.AndAlso(body, Expression.LessThanOrEqual(spent.Body, Expression.Constant(max)));
        return Expression.Lambda<Func<Customer, bool>>(body, spent.Parameters[0]);
    }
}

// La última compra es la orden más reciente en cualquier estado, igual que lastOrderAt del listado.
// Un cliente sin órdenes no tiene última compra y no entra en ningún rango.
public sealed class CustomerLastOrderBetweenSpecification(IQueryable<Order> orders, DateRange range) : Specification<Customer>
{
    public override Expression<Func<Customer, bool>> ToExpression()
    {
        var source = orders;
        return range.Contains((Customer c) => source.Where(o => o.CustomerId == c.Id).Max(o => (DateTimeOffset?)o.PlacedAt));
    }
}

// Órdenes cuyo cliente cumple un filtro: WHERE customer_id IN (SELECT id FROM customers WHERE ...).
// Order no tiene navegación hacia Customer (es otro aggregate), por eso la subconsulta.
// Incluye clientes borrados: sus órdenes son ventas reales y deben aparecer al buscarlas.
public sealed class OrderCustomerMatchesSpecification(IQueryable<Customer> customers, Specification<Customer> customerFilter)
    : Specification<Order>
{
    public override Expression<Func<Order, bool>> ToExpression()
    {
        var matching = customers
            .IgnoreQueryFilters([CrmDbContext.SoftDeleteFilter])
            .Where(customerFilter.ToExpression())
            .Select(c => c.Id);
        return o => matching.Contains(o.CustomerId);
    }
}

internal sealed class OrderSpecifications(CrmDbContext db) : IOrderSpecifications
{
    public Specification<Order> CustomerMatches(Specification<Customer> customerFilter) =>
        new OrderCustomerMatchesSpecification(db.Customers, customerFilter);
}

internal sealed class CustomerSpecifications(CrmDbContext db) : ICustomerSpecifications
{
    public Specification<Customer> TrackingEquals(string key, string value) => new CustomerTrackingSpecification(key, value);

    public Specification<Customer> SpentBetween(decimal? minSpent, decimal? maxSpent) =>
        new CustomerSpentBetweenSpecification(db.Orders, minSpent, maxSpent);

    public Specification<Customer> LastOrderBetween(DateTimeOffset? from, DateTimeOffset? to) =>
        new CustomerLastOrderBetweenSpecification(db.Orders, DateRange.Create(from, to, "lastOrder"));
}
