using System.Linq.Expressions;
using System.Text.Json;
using Crm.Application;
using Crm.Domain;
using Microsoft.EntityFrameworkCore;

namespace Crm.Infrastructure;

// Se traduce a tracking_json @> '{"clave":"valor"}', que aprovecha el índice GIN jsonb_path_ops
// de db/crm.sql. Solo funciona en una consulta a la base: IsSatisfiedBy en memoria lanzaría excepción.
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
// La razón de elegirla está en docs/decisiones.md.
public sealed class CustomerMinSpentSpecification(IQueryable<Order> orders, decimal minSpent) : Specification<Customer>
{
    public override Expression<Func<Customer, bool>> ToExpression()
    {
        var source = orders;
        var min = minSpent;
        var countsAsSpent = OrderRepository.CountsAsSpent;
        return c => (source.Where(o => o.CustomerId == c.Id).Where(countsAsSpent).Sum(o => (decimal?)o.Total) ?? 0m) >= min;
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

    public Specification<Customer> MinSpent(decimal minSpent) => new CustomerMinSpentSpecification(db.Orders, minSpent);
}
