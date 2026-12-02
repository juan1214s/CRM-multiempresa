namespace Crm.Application;

/// <summary>Datos para crear una suscripción de webhooks.</summary>
/// <param name="Url">Dirección que recibirá los avisos. Obligatoria, https, máximo 2000 caracteres. Ejemplo: "https://tienda.ejemplo.com/webhooks/crm".</param>
/// <param name="EventTypes">Tipos de evento con el formato área.acción, o "*" para todos. Al menos uno. Ejemplo: ["customer.created", "order.status_changed"].</param>
public sealed record CreateSubscriptionRequest(string Url, IReadOnlyList<string>? EventTypes);

/// <summary>Suscripción recién creada, con su secreto.</summary>
/// <param name="Id">Identificador de la suscripción.</param>
/// <param name="Url">Dirección que recibirá los avisos.</param>
/// <param name="EventTypes">Tipos de evento suscritos.</param>
/// <param name="Secret">Secreto para verificar la firma X-Webhook-Signature. Solo aparece en esta respuesta. Ejemplo: "whsec_3q2-7wEAAAA...".</param>
/// <param name="CreatedAt">Fecha de creación en UTC.</param>
public sealed record CreatedSubscriptionResponse(long Id, string Url, IReadOnlyList<string> EventTypes, string Secret, DateTimeOffset CreatedAt);

/// <summary>Suscripción de webhooks, sin el secreto.</summary>
/// <param name="Id">Identificador de la suscripción.</param>
/// <param name="Url">Dirección que recibe los avisos.</param>
/// <param name="EventTypes">Tipos de evento suscritos.</param>
/// <param name="Active">false si se desactivó; ya no recibe entregas nuevas.</param>
/// <param name="CreatedAt">Fecha de creación en UTC.</param>
public sealed record SubscriptionResponse(long Id, string Url, IReadOnlyList<string> EventTypes, bool Active, DateTimeOffset CreatedAt);

/// <summary>Filtros del listado de entregas.</summary>
/// <param name="Status">"pending", "delivered" o "failed". Opcional.</param>
/// <param name="Take">Cuántas devolver, las más nuevas primero. Por defecto 50, máximo 200.</param>
public sealed record DeliverySearchRequest(string? Status = null, int? Take = null);

/// <summary>Un intento de aviso de un evento a una suscripción.</summary>
/// <param name="Id">Identificador de la entrega.</param>
/// <param name="EventId">Evento que se avisa.</param>
/// <param name="EventType">Tipo del evento. Ejemplo: "customer.created".</param>
/// <param name="SubscriptionId">Suscripción destino.</param>
/// <param name="Status">"pending", "delivered" o "failed".</param>
/// <param name="Attempt">Intentos realizados (máximo 6).</param>
/// <param name="ResponseCode">Código HTTP de la última respuesta, si hubo.</param>
/// <param name="ResponseBody">Primeros 500 caracteres de la última respuesta, si hubo.</param>
/// <param name="AttemptedAt">Fecha del último intento en UTC.</param>
/// <param name="NextRetryAt">Cuándo se intentará de nuevo, en UTC; null si ya no habrá más intentos.</param>
/// <param name="CreatedAt">Fecha de creación en UTC.</param>
public sealed record DeliveryResponse(
    long Id, long EventId, string EventType, long SubscriptionId, string Status, int Attempt,
    int? ResponseCode, string? ResponseBody, DateTimeOffset? AttemptedAt, DateTimeOffset? NextRetryAt, DateTimeOffset CreatedAt);
