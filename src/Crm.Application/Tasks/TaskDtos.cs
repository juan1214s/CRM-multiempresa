namespace Crm.Application;

/// <summary>Datos para crear una tarea.</summary>
/// <param name="CustomerId">Cliente al que se refiere la tarea. Obligatorio; debe ser de la empresa y no estar borrado. Ejemplo: 42.</param>
/// <param name="Title">Qué hay que hacer. Obligatorio, de 1 a 300 caracteres. Ejemplo: "Llamar para confirmar la dirección".</param>
/// <param name="DueAt">Fecha límite, con zona horaria; se guarda en UTC. Opcional. Ejemplo: "2026-12-10T15:00:00-05:00".</param>
/// <param name="AssignedTo">Responsable, en texto libre. Opcional, máximo 100 caracteres. Ejemplo: "laura".</param>
public sealed record CreateTaskRequest(long CustomerId, string Title, DateTimeOffset? DueAt = null, string? AssignedTo = null);

/// <summary>Filtros del listado de tareas. Todos opcionales y combinados con Y.</summary>
/// <param name="CustomerId">Solo las tareas de este cliente. Ejemplo: 42.</param>
/// <param name="Status">"open" o "done".</param>
/// <param name="Page">Página, empezando en 1. Por defecto 1.</param>
/// <param name="PageSize">Tamaño de página. Por defecto 20, máximo 100.</param>
public sealed record TaskSearchRequest(long? CustomerId = null, string? Status = null, int? Page = null, int? PageSize = null);

/// <summary>Una tarea.</summary>
/// <param name="Id">Identificador de la tarea. Ejemplo: 7.</param>
/// <param name="CustomerId">Cliente al que se refiere.</param>
/// <param name="Title">Qué hay que hacer.</param>
/// <param name="DueAt">Fecha límite en UTC, si tiene.</param>
/// <param name="Status">"open" o "done".</param>
/// <param name="AssignedTo">Responsable, si tiene.</param>
/// <param name="CreatedAt">Fecha de creación en UTC.</param>
/// <param name="CompletedAt">Fecha en que se completó, en UTC; null si sigue abierta.</param>
public sealed record TaskResponse(
    long Id, long CustomerId, string Title, DateTimeOffset? DueAt, string Status,
    string? AssignedTo, DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt);
