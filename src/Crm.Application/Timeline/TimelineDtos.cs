using System.Text.Json;

namespace Crm.Application;

/// <summary>Un hecho del historial del cliente.</summary>
/// <param name="Id">Identificador del evento. Ejemplo: 17.</param>
/// <param name="Type">Tipo con el formato área.acción. Ejemplo: "customer.created".</param>
/// <param name="Data">Datos del evento; su forma depende del tipo. Ejemplo: {"email": "ana@correo.com", "firstName": "Ana", "lastName": null}.</param>
/// <param name="CreatedAt">Momento del hecho en UTC.</param>
public sealed record TimelineItemResponse(long Id, string Type, JsonElement Data, DateTimeOffset CreatedAt);
