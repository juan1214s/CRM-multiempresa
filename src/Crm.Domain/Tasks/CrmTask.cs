namespace Crm.Domain;

// Aggregate propio y no parte de Customer: una tarea se crea, se lista y se completa
// por su cuenta, y cargar todas las tareas para tocar un cliente no tendría sentido.
public sealed class CrmTask : AggregateRoot, IAccountScoped
{
    public const int TitleMaxLength = 300;
    public const int AssignedToMaxLength = 100;

    private CrmTask() { }

    public long AccountId { get; private set; }
    public long CustomerId { get; private set; }
    public string Title { get; private set; } = null!;
    public DateTimeOffset? DueAt { get; private set; }
    public CrmTaskStatus Status { get; private set; }
    public string? AssignedTo { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    // Recibe el cliente y no su Id: así es imposible crear una tarea para un cliente
    // de otra cuenta o que no existe, porque hay que haberlo cargado primero.
    public static CrmTask Create(Customer customer, string title, DateTimeOffset? dueAt, string? assignedTo)
    {
        ArgumentNullException.ThrowIfNull(customer);

        var task = new CrmTask
        {
            AccountId = customer.AccountId,
            CustomerId = customer.Id,
            Title = Text.Required(title, "title", TitleMaxLength),
            DueAt = dueAt?.ToUniversalTime(),
            Status = CrmTaskStatus.Open,
            AssignedTo = Text.Optional(assignedTo, "assignedTo", AssignedToMaxLength),
            CreatedAt = DateTimeOffset.UtcNow
        };

        task.Raise(new DomainEvent("task.created",
            () => new { taskId = task.Id, task.Title, task.DueAt, task.AssignedTo },
            () => task.CustomerId));
        return task;
    }

    // A diferencia de bloquear dos veces, completar dos veces sí es un error: quien lo intenta
    // probablemente trabaja con datos viejos, y conviene que se entere.
    public void Complete()
    {
        if (Status == CrmTaskStatus.Done)
            throw new DomainException("La tarea ya está completada.");

        Status = CrmTaskStatus.Done;
        CompletedAt = DateTimeOffset.UtcNow;
        Raise(new DomainEvent("task.completed", () => new { taskId = Id, Title }, () => CustomerId));
    }
}
