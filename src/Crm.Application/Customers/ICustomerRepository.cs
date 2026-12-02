using Crm.Domain;

namespace Crm.Application;

// Todas las consultas pasan por el filtro global: solo ven clientes de la cuenta actual
// que no estén borrados. Por eso ninguna firma recibe un accountId.
public interface ICustomerRepository
{
    void Add(Customer customer);
    Task<Customer?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<bool> EmailExistsAsync(string normalizedEmail, CancellationToken cancellationToken = default);
    Task<(IReadOnlyList<Customer> Items, int Total)> ListAsync(
        Specification<Customer> filter, Paging paging, CancellationToken cancellationToken = default);
}
