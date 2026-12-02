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

internal sealed class CustomerSpecifications : ICustomerSpecifications
{
    public Specification<Customer> TrackingEquals(string key, string value) => new CustomerTrackingSpecification(key, value);
}
