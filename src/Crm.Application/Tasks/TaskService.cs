using Crm.Domain;

namespace Crm.Application;

public sealed class TaskService(ITaskRepository tasks, ICustomerRepository customers, IUnitOfWork unitOfWork)
{
    public async Task<TaskResponse> CreateAsync(CreateTaskRequest request, CancellationToken cancellationToken = default)
    {
        // El cliente se busca con el filtro global: uno de otra empresa o borrado da 404,
        // y la tarea hereda la cuenta del cliente en vez de recibirla de la petición.
        var customer = await customers.GetByIdAsync(request.CustomerId, cancellationToken)
            ?? throw new NotFoundException($"No existe el cliente {request.CustomerId}.");

        var task = CrmTask.Create(customer, request.Title, request.DueAt, request.AssignedTo);
        tasks.Add(task);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToResponse(task);
    }

    public async Task<PagedResult<TaskResponse>> ListAsync(TaskSearchRequest search, CancellationToken cancellationToken = default)
    {
        CrmTaskStatus? status = string.IsNullOrWhiteSpace(search.Status)
            ? null
            : EnumText.Parse<CrmTaskStatus>(search.Status, "El estado debe ser open o done.");
        var paging = Paging.From(search.Page, search.PageSize);

        var (items, total) = await tasks.ListAsync(search.CustomerId, status, paging, cancellationToken);
        return new PagedResult<TaskResponse>(items.Select(ToResponse).ToList(), paging.Page, paging.PageSize, total);
    }

    public async Task<TaskResponse> CompleteAsync(long id, CancellationToken cancellationToken = default)
    {
        var task = await tasks.GetByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException($"No existe la tarea {id}.");

        task.Complete();
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToResponse(task);
    }

    private static TaskResponse ToResponse(CrmTask t) => new(
        t.Id, t.CustomerId, t.Title, t.DueAt, EnumText.ToText(t.Status), t.AssignedTo, t.CreatedAt, t.CompletedAt);
}
