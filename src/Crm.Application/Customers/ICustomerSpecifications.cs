using Crm.Domain;

namespace Crm.Application;

// Algunos filtros necesitan cosas que solo existen en Infrastructure (una función de Postgres,
// una subconsulta sobre otra tabla). Este puerto deja que Application los combine con
// los de dominio sin saber que existen EF Core ni Npgsql.
public interface ICustomerSpecifications
{
    Specification<Customer> TrackingEquals(string key, string value);

    // Las dos necesitan una subconsulta sobre orders, algo que solo Infrastructure sabe construir.
    // Gasto total entre los extremos presentes, ambos incluidos.
    Specification<Customer> SpentBetween(decimal? minSpent, decimal? maxSpent);

    // Última compra en [from, to). Lanza DomainException si el rango está vacío o invertido.
    Specification<Customer> LastOrderBetween(DateTimeOffset? from, DateTimeOffset? to);
}
