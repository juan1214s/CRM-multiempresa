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

    // Email y nombre de varios clientes en una sola consulta, para mostrar quién compró en un listado
    // de órdenes. Excepción a la regla de arriba: incluye a los borrados (con Deleted = true), porque
    // sus órdenes se siguen mostrando. El filtro de cuenta se aplica igual.
    Task<IReadOnlyDictionary<long, CustomerContact>> GetContactsAsync(
        IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default);
}

public sealed record CustomerContact(string Email, string? FirstName, string? LastName, bool Deleted)
{
    public string? FullName => string.Join(" ", new[] { FirstName, LastName }.Where(p => !string.IsNullOrWhiteSpace(p))) is { Length: > 0 } name
        ? name
        : null;
}
