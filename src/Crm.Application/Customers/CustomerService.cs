using Crm.Domain;

namespace Crm.Application;

public sealed class CustomerService(ICustomerRepository customers, IUnitOfWork unitOfWork, ICurrentAccount currentAccount)
{
    public async Task<CustomerDetailResponse> CreateAsync(CreateCustomerRequest request, CancellationToken cancellationToken = default)
    {
        var customer = Customer.Create(
            currentAccount.AccountId, request.Email, request.FirstName, request.LastName, request.Phone, request.Tracking);

        // Esta comprobación da un mensaje claro en el caso normal. El índice único parcial
        // de la base cubre la carrera entre dos peticiones simultáneas (también termina en 409).
        if (await customers.EmailExistsAsync(customer.Email, cancellationToken))
            throw new ConflictException($"Ya existe un cliente con el email {customer.Email}.");

        customers.Add(customer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDetail(customer);
    }

    public async Task<CustomerDetailResponse> GetAsync(long id, CancellationToken cancellationToken = default) =>
        ToDetail(await LoadAsync(id, cancellationToken));

    public async Task<PagedResult<CustomerSummaryResponse>> ListAsync(int? page, int? pageSize, CancellationToken cancellationToken = default)
    {
        var paging = Paging.From(page, pageSize);
        var (items, total) = await customers.ListAsync(paging, cancellationToken);
        return new PagedResult<CustomerSummaryResponse>(
            items.Select(c => new CustomerSummaryResponse(c.Id, c.Email, c.FirstName, c.LastName, ToText(c.Status), c.CreatedAt)).ToList(),
            paging.Page, paging.PageSize, total);
    }

    public async Task<CustomerDetailResponse> UpdateAsync(long id, UpdateCustomerRequest request, CancellationToken cancellationToken = default)
    {
        var customer = await LoadAsync(id, cancellationToken);
        customer.UpdateProfile(request.FirstName, request.LastName, request.Phone);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDetail(customer);
    }

    public async Task<AddressResponse> AddAddressAsync(long id, AddAddressRequest request, CancellationToken cancellationToken = default)
    {
        var customer = await LoadAsync(id, cancellationToken);
        var address = customer.AddAddress(
            ParseAddressType(request.Type), request.Line1, request.Line2, request.City,
            request.State, request.PostalCode, request.Country, request.IsDefault);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToResponse(address);
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        var customer = await LoadAsync(id, cancellationToken);
        customer.Delete();
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    // Un cliente de otra empresa y uno que no existe dan el mismo 404: el filtro global
    // los hace indistinguibles, y así no se confirma que el Id exista en otra cuenta.
    private async Task<Customer> LoadAsync(long id, CancellationToken cancellationToken) =>
        await customers.GetByIdAsync(id, cancellationToken)
        ?? throw new NotFoundException($"No existe el cliente {id}.");

    private static AddressType ParseAddressType(string? type) =>
        Enum.TryParse<AddressType>(type?.Trim(), ignoreCase: true, out var parsed) && Enum.IsDefined(parsed) && !int.TryParse(type, out _)
            ? parsed
            : throw new DomainException("El tipo de dirección debe ser shipping o billing.");

    private static string ToText<TEnum>(TEnum value) where TEnum : struct, Enum =>
        value.ToString().ToLowerInvariant();

    private static CustomerDetailResponse ToDetail(Customer c) => new(
        c.Id, c.Email, c.FirstName, c.LastName, c.Phone, ToText(c.Status), c.Tracking,
        c.Addresses.OrderBy(a => a.Id).Select(ToResponse).ToList(), c.CreatedAt, c.UpdatedAt);

    private static AddressResponse ToResponse(Address a) => new(
        a.Id, ToText(a.Type), a.Line1, a.Line2, a.City, a.State, a.PostalCode, a.Country, a.IsDefault);
}
