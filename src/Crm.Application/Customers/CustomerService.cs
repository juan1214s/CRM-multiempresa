using Crm.Domain;

namespace Crm.Application;

public sealed class CustomerService(
    ICustomerRepository customers,
    ITagRepository tags,
    IUnitOfWork unitOfWork,
    ICurrentAccount currentAccount,
    ICustomerSpecifications specifications)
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

    public async Task<PagedResult<CustomerSummaryResponse>> ListAsync(CustomerSearchRequest search, CancellationToken cancellationToken = default)
    {
        var paging = Paging.From(search.Page, search.PageSize);
        var (items, total) = await customers.ListAsync(BuildFilter(search), paging, cancellationToken);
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

    public async Task<CustomerDetailResponse> ReplaceTrackingAsync(long id, ReplaceTrackingRequest request, CancellationToken cancellationToken = default)
    {
        var customer = await LoadAsync(id, cancellationToken);
        customer.ReplaceTracking(request.Tracking);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDetail(customer);
    }

    // Cada filtro presente suma una especificación con Y; sin filtros queda All, que no filtra nada.
    private Specification<Customer> BuildFilter(CustomerSearchRequest search)
    {
        var filter = Specification<Customer>.All;

        if (!string.IsNullOrWhiteSpace(search.Text))
            filter = filter.And(new CustomerTextSpecification(search.Text));

        if (!string.IsNullOrWhiteSpace(search.Tag))
            filter = filter.And(new CustomerTagSpecification(search.Tag));

        if (!string.IsNullOrWhiteSpace(search.Status))
            filter = filter.And(new CustomerStatusSpecification(ParseEnum<CustomerStatus>(search.Status, "El estado debe ser active o blocked.")));

        var hasKey = !string.IsNullOrWhiteSpace(search.TrackingKey);
        var hasValue = search.TrackingValue is not null;
        if (hasKey != hasValue)
            throw new DomainException("trackingKey y trackingValue van siempre juntos.");
        if (hasKey)
            filter = filter.And(specifications.TrackingEquals(search.TrackingKey!.Trim(), search.TrackingValue!));

        return filter;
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

    public async Task<NoteResponse> AddNoteAsync(long id, AddNoteRequest request, CancellationToken cancellationToken = default)
    {
        var customer = await LoadAsync(id, cancellationToken);
        var note = customer.AddNote(request.Body, request.Author);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToResponse(note);
    }

    public async Task<IReadOnlyList<string>> AddTagAsync(long id, AddTagRequest request, CancellationToken cancellationToken = default)
    {
        var customer = await LoadAsync(id, cancellationToken);
        var name = Tag.NormalizeName(request.Name);

        // La etiqueta es de la empresa, no del cliente: si no existe se crea aquí
        // y queda disponible para todos sus clientes.
        var tag = await tags.GetByNameAsync(name, cancellationToken);
        if (tag is null)
        {
            tag = Tag.Create(currentAccount.AccountId, name);
            tags.Add(tag);
        }

        if (customer.AddTag(tag))
            await unitOfWork.SaveChangesAsync(cancellationToken);
        return TagNames(customer);
    }

    public async Task RemoveTagAsync(long id, string tagName, CancellationToken cancellationToken = default)
    {
        var customer = await LoadAsync(id, cancellationToken);
        if (customer.RemoveTag(tagName))
            await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task<CustomerDetailResponse> BlockAsync(long id, CancellationToken cancellationToken = default)
    {
        var customer = await LoadAsync(id, cancellationToken);
        customer.Block();
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDetail(customer);
    }

    public async Task<CustomerDetailResponse> UnblockAsync(long id, CancellationToken cancellationToken = default)
    {
        var customer = await LoadAsync(id, cancellationToken);
        customer.Unblock();
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDetail(customer);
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
        ParseEnum<AddressType>(type, "El tipo de dirección debe ser shipping o billing.");

    // Rechaza números ("0", "1"): Enum.TryParse los aceptaría y "status=1" filtraría por blocked.
    private static TEnum ParseEnum<TEnum>(string? text, string error) where TEnum : struct, Enum =>
        !int.TryParse(text, out _) && Enum.TryParse<TEnum>(text?.Trim(), ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : throw new DomainException(error);

    private static string ToText<TEnum>(TEnum value) where TEnum : struct, Enum =>
        value.ToString().ToLowerInvariant();

    private static CustomerDetailResponse ToDetail(Customer c) => new(
        c.Id, c.Email, c.FirstName, c.LastName, c.Phone, ToText(c.Status), c.Tracking,
        c.Addresses.OrderBy(a => a.Id).Select(ToResponse).ToList(),
        TagNames(c),
        c.Notes.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).Select(ToResponse).ToList(),
        c.CreatedAt, c.UpdatedAt);

    private static IReadOnlyList<string> TagNames(Customer c) => c.Tags.Select(t => t.Tag.Name).Order().ToList();

    private static NoteResponse ToResponse(CustomerNote n) => new(n.Id, n.Body, n.Author, n.CreatedAt);

    private static AddressResponse ToResponse(Address a) => new(
        a.Id, ToText(a.Type), a.Line1, a.Line2, a.City, a.State, a.PostalCode, a.Country, a.IsDefault);
}
