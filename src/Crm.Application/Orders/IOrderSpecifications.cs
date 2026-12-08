using Crm.Domain;

namespace Crm.Application;

// Filtros de órdenes que necesitan mirar otra tabla, algo que solo Infrastructure sabe construir
// (igual que ICustomerSpecifications.MinSpent mira las órdenes desde los clientes).
public interface IOrderSpecifications
{
    // Órdenes cuyo cliente cumple el filtro, incluidos los clientes borrados.
    Specification<Order> CustomerMatches(Specification<Customer> customerFilter);
}
