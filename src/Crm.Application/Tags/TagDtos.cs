namespace Crm.Application;

/// <summary>Etiqueta que se pone a un cliente.</summary>
/// <param name="Name">Nombre de la etiqueta. Obligatorio, de 1 a 60 caracteres. Se guarda en minúsculas. Si no existe en la empresa, se crea. Ejemplo: "vip".</param>
public sealed record AddTagRequest(string Name);

/// <summary>Etiqueta de la empresa.</summary>
/// <param name="Id">Identificador de la etiqueta.</param>
/// <param name="Name">Nombre en minúsculas. Ejemplo: "vip".</param>
/// <param name="CreatedAt">Fecha de creación en UTC.</param>
public sealed record TagResponse(long Id, string Name, DateTimeOffset CreatedAt);

/// <summary>Datos de una nota interna.</summary>
/// <param name="Body">Texto de la nota. Obligatorio, de 1 a 5000 caracteres. Ejemplo: "Pidió factura a nombre de la empresa".</param>
/// <param name="Author">Quién la escribe. Opcional, máximo 100 caracteres. Ejemplo: "laura".</param>
public sealed record AddNoteRequest(string Body, string? Author = null);

/// <summary>Nota interna sobre un cliente.</summary>
/// <param name="Id">Identificador de la nota.</param>
/// <param name="Body">Texto de la nota.</param>
/// <param name="Author">Quién la escribió, si se indicó.</param>
/// <param name="CreatedAt">Fecha en UTC.</param>
public sealed record NoteResponse(long Id, string Body, string? Author, DateTimeOffset CreatedAt);
