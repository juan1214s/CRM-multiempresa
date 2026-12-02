using Crm.Application;
using Crm.Domain;
using Microsoft.EntityFrameworkCore;

namespace Crm.Infrastructure;

internal sealed class CustomerRepository(CrmDbContext db) : ICustomerRepository
{
    public void Add(Customer customer) => db.Customers.Add(customer);

    public Task<Customer?> GetByIdAsync(long id, CancellationToken cancellationToken = default) =>
        db.Customers
            .Include(c => c.Addresses)
            .Include(c => c.Notes)
            .Include(c => c.Tags).ThenInclude(ct => ct.Tag)
            // Varias colecciones en un solo JOIN multiplicarían las filas (direcciones × notas × etiquetas).
            .AsSplitQuery()
            .FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<bool> EmailExistsAsync(string normalizedEmail, CancellationToken cancellationToken = default) =>
        db.Customers.AnyAsync(c => c.Email == normalizedEmail, cancellationToken);

    public async Task<(IReadOnlyList<Customer> Items, int Total)> ListAsync(
        Specification<Customer> filter, Paging paging, CancellationToken cancellationToken = default)
    {
        var query = db.Customers.AsNoTracking().Where(filter.ToExpression());
        var total = await query.CountAsync(cancellationToken);
        // Id como desempate: dos clientes creados en el mismo instante no deben
        // cambiar de página entre una consulta y la siguiente.
        var items = await query
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id)
            .Skip(paging.Skip).Take(paging.PageSize)
            .ToListAsync(cancellationToken);
        return (items, total);
    }
}
