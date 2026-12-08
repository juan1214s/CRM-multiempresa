using Crm.Domain;

namespace Crm.Application;

public interface IOrderRepository
{
    void Add(Order order);
    Task<Order?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<Order?> GetByExternalIdAsync(string externalId, CancellationToken cancellationToken = default);
    // De la compra más reciente a la más antigua.
    Task<(IReadOnlyList<Order> Items, int Total)> ListAsync(
        Specification<Order> filter, Paging paging, CancellationToken cancellationToken = default);

    // Se calcula con una consulta agregada en la base: cargar todas las órdenes para sumarlas
    // en memoria escalaría con el historial del cliente.
    Task<CustomerOrderSummary> GetCustomerSummaryAsync(long customerId, CancellationToken cancellationToken = default);

    // Lo mismo para una página de clientes en una sola consulta. Trae una entrada por cada Id
    // pedido, incluidos los clientes sin órdenes.
    Task<IReadOnlyDictionary<long, CustomerOrderSummary>> GetCustomerSummariesAsync(
        IReadOnlyCollection<long> customerIds, CancellationToken cancellationToken = default);
}

public sealed record CustomerOrderSummary(int OrdersCount, decimal TotalSpent, DateTimeOffset? LastOrderAt)
{
    public static readonly CustomerOrderSummary Empty = new(0, 0m, null);
}
