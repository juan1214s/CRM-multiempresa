using Crm.Domain;

namespace Crm.Application;

// El filtro por tracking usa una función propia de Postgres (jsonb @>), así que su
// especificación vive en Infrastructure. Este puerto deja que Application la combine
// con las de dominio sin saber que existe Npgsql.
public interface ICustomerSpecifications
{
    Specification<Customer> TrackingEquals(string key, string value);
}
