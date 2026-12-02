using Crm.Application;

namespace Crm.Api;

public static class TaskEndpoints
{
    public static IEndpointRouteBuilder MapTaskEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/tasks").WithTags("Tareas");

        group.MapPost("/", async (CreateTaskRequest request, TaskService service, CancellationToken ct) =>
            {
                var created = await service.CreateAsync(request, ct);
                return Results.Created($"/api/tasks/{created.Id}", created);
            })
            .WithName("CreateTask")
            .WithSummary("Crea una tarea sobre un cliente.")
            .WithDescription(
                "customerId debe ser un cliente de la empresa que no esté borrado. title es obligatorio, de 1 a 300 caracteres; " +
                "dueAt es opcional y se guarda en UTC; assignedTo es opcional, máximo 100 caracteres. La tarea nace abierta. " +
                "Levanta task.created, que aparece en la línea de tiempo del cliente.")
            .Produces<TaskResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/", async ([AsParameters] TaskSearchRequest search, TaskService service, CancellationToken ct) =>
                Results.Ok(await service.ListAsync(search, ct)))
            .WithName("ListTasks")
            .WithSummary("Lista paginada de tareas.")
            .WithDescription(
                "Filtros opcionales: customerId y status (open o done). Ordena por fecha límite, lo que vence antes primero " +
                "y las tareas sin fecha al final. page empieza en 1; pageSize vale 20 por defecto y como máximo 100. No levanta eventos.")
            .Produces<PagedResult<TaskResponse>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapPost("/{id:long}/complete", async (long id, TaskService service, CancellationToken ct) =>
                Results.Ok(await service.CompleteAsync(id, ct)))
            .WithName("CompleteTask")
            .WithSummary("Marca una tarea como completada.")
            .WithDescription(
                "Cambia el estado a done y guarda la fecha. Completar una tarea ya completada responde 400. " +
                "Una tarea de otra empresa responde 404. Levanta task.completed.")
            .Produces<TaskResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
