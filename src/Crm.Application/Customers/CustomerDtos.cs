namespace Crm.Application;

/// <summary>Datos para registrar un cliente.</summary>
/// <param name="Email">Email del cliente. Obligatorio, máximo 320 caracteres. Se guarda en minúsculas y sin espacios. Único por empresa entre clientes no borrados. Ejemplo: "ana@correo.com".</param>
/// <param name="FirstName">Nombre. Opcional, máximo 100 caracteres. Ejemplo: "Ana".</param>
/// <param name="LastName">Apellido. Opcional, máximo 100 caracteres. Ejemplo: "Gómez".</param>
/// <param name="Phone">Teléfono en texto libre. Opcional, máximo 30 caracteres. Ejemplo: "+57 300 123 4567".</param>
/// <param name="Tracking">Datos de campaña como pares clave-valor. Opcional, máximo 20 claves de hasta 50 caracteres y valores de hasta 500. Ejemplo: {"utm_source": "instagram"}.</param>
public sealed record CreateCustomerRequest(
    string Email,
    string? FirstName = null,
    string? LastName = null,
    string? Phone = null,
    Dictionary<string, string>? Tracking = null);

/// <summary>Datos del perfil que se pueden cambiar. Un campo vacío o ausente queda en null.</summary>
/// <param name="FirstName">Nombre. Máximo 100 caracteres. Ejemplo: "Ana".</param>
/// <param name="LastName">Apellido. Máximo 100 caracteres. Ejemplo: "Gómez".</param>
/// <param name="Phone">Teléfono. Máximo 30 caracteres. Ejemplo: "+57 300 123 4567".</param>
public sealed record UpdateCustomerRequest(string? FirstName, string? LastName, string? Phone);

/// <summary>Tracking nuevo del cliente; reemplaza el anterior por completo.</summary>
/// <param name="Tracking">Pares clave-valor. Máximo 20 claves de hasta 50 caracteres y valores de hasta 500. Un objeto vacío borra todo el tracking. Ejemplo: {"utm_source": "google", "utm_campaign": "navidad"}.</param>
public sealed record ReplaceTrackingRequest(Dictionary<string, string>? Tracking);

/// <summary>Filtros del listado de clientes. Todos son opcionales y se combinan con Y.</summary>
/// <param name="Text">Busca en email, nombre y apellido a la vez, sin distinguir mayúsculas. Máximo 100 caracteres. Ejemplo: "ana".</param>
/// <param name="Q">Búsqueda rápida, la misma del listado de órdenes: solo dígitos busca por id; con "@", por email que contenga el texto; si no, por apellido que lo contenga. Máximo 100 caracteres. Ejemplo: "gómez".</param>
/// <param name="FirstName">El nombre contiene este texto, sin distinguir mayúsculas. Máximo 100 caracteres. Ejemplo: "ana".</param>
/// <param name="LastName">El apellido contiene este texto, sin distinguir mayúsculas. Máximo 100 caracteres. Ejemplo: "gómez".</param>
/// <param name="Email">El email contiene este texto, sin distinguir mayúsculas. Máximo 100 caracteres. Ejemplo: "@empresa.com".</param>
/// <param name="Phone">El teléfono contiene estos dígitos; se ignoran espacios, guiones y signos. Ejemplo: "300 123".</param>
/// <param name="MarketingConsent">true: solo quienes aceptan marketing; false: solo quienes no.</param>
/// <param name="CreatedFrom">Creados desde este momento (incluido). ISO 8601 con zona. Ejemplo: "2026-12-01T00:00:00-05:00".</param>
/// <param name="CreatedTo">Creados antes de este momento (excluido).</param>
/// <param name="UpdatedFrom">Modificados desde este momento (incluido): perfil, etiquetas, tracking, consentimiento o direcciones.</param>
/// <param name="UpdatedTo">Modificados antes de este momento (excluido).</param>
/// <param name="LastOrderFrom">Última compra desde este momento (incluido). Los clientes sin órdenes no entran.</param>
/// <param name="LastOrderTo">Última compra antes de este momento (excluido). Ejemplo: hace 90 días, para ver quién dejó de comprar.</param>
/// <param name="MaxSpent">Solo clientes cuyo total gastado sea menor o igual a este valor. Ejemplo: 500000.</param>
/// <param name="Tag">Nombre de una etiqueta que el cliente debe tener. Ejemplo: "vip".</param>
/// <param name="Status">"active" o "blocked".</param>
/// <param name="TrackingKey">Clave de tracking. Va siempre junto con trackingValue. Ejemplo: "utm_source".</param>
/// <param name="TrackingValue">Valor exacto de esa clave. Ejemplo: "instagram".</param>
/// <param name="MinSpent">Solo clientes cuyo total gastado (órdenes paid, shipped y delivered) sea mayor o igual a este valor. Ejemplo: 100000.</param>
/// <param name="Page">Página, empezando en 1. Por defecto 1.</param>
/// <param name="PageSize">Tamaño de página. Por defecto 20, máximo 100.</param>
public sealed record CustomerSearchRequest(
    string? Text = null,
    string? Tag = null,
    string? Status = null,
    string? TrackingKey = null,
    string? TrackingValue = null,
    decimal? MinSpent = null,
    int? Page = null,
    int? PageSize = null,
    string? Q = null,
    string? FirstName = null,
    string? LastName = null,
    string? Email = null,
    string? Phone = null,
    bool? MarketingConsent = null,
    DateTimeOffset? CreatedFrom = null,
    DateTimeOffset? CreatedTo = null,
    DateTimeOffset? UpdatedFrom = null,
    DateTimeOffset? UpdatedTo = null,
    DateTimeOffset? LastOrderFrom = null,
    DateTimeOffset? LastOrderTo = null,
    decimal? MaxSpent = null);

/// <summary>Datos para agregar una dirección.</summary>
/// <param name="Type">"shipping" (envío) o "billing" (facturación). Obligatorio.</param>
/// <param name="Line1">Calle y número. Obligatorio, máximo 200 caracteres. Ejemplo: "Calle 10 # 43-12".</param>
/// <param name="Line2">Complemento. Opcional, máximo 200 caracteres. Ejemplo: "Apto 501".</param>
/// <param name="City">Ciudad. Obligatoria, máximo 100 caracteres. Ejemplo: "Medellín".</param>
/// <param name="State">Departamento o estado. Opcional, máximo 100 caracteres. Ejemplo: "Antioquia".</param>
/// <param name="PostalCode">Código postal. Opcional, máximo 20 caracteres. Ejemplo: "050021".</param>
/// <param name="Country">País en ISO 3166 de 2 letras. Obligatorio, se pasa a mayúsculas. Ejemplo: "CO".</param>
/// <param name="IsDefault">Si es la dirección por defecto de su tipo. Marcarla quita la marca a la anterior del mismo tipo.</param>
public sealed record AddAddressRequest(
    string Type,
    string Line1,
    string? Line2,
    string City,
    string? State,
    string? PostalCode,
    string Country,
    bool IsDefault = false);

/// <summary>Dirección de un cliente.</summary>
/// <param name="Id">Identificador de la dirección.</param>
/// <param name="Type">"shipping" o "billing".</param>
/// <param name="Line1">Calle y número.</param>
/// <param name="Line2">Complemento.</param>
/// <param name="City">Ciudad.</param>
/// <param name="State">Departamento o estado.</param>
/// <param name="PostalCode">Código postal.</param>
/// <param name="Country">País ISO de 2 letras. Ejemplo: "CO".</param>
/// <param name="IsDefault">Si es la dirección por defecto de su tipo.</param>
public sealed record AddressResponse(
    long Id, string Type, string Line1, string? Line2, string City,
    string? State, string? PostalCode, string Country, bool IsDefault);

/// <summary>Cliente con todos sus datos.</summary>
/// <param name="Id">Identificador del cliente. Ejemplo: 42.</param>
/// <param name="Email">Email normalizado. Ejemplo: "ana@correo.com".</param>
/// <param name="FirstName">Nombre.</param>
/// <param name="LastName">Apellido.</param>
/// <param name="Phone">Teléfono.</param>
/// <param name="Status">"active" o "blocked".</param>
/// <param name="Tracking">Datos de campaña. Ejemplo: {"utm_source": "instagram"}.</param>
/// <param name="Addresses">Direcciones del cliente.</param>
/// <param name="Tags">Nombres de sus etiquetas, en orden alfabético. Ejemplo: ["mayorista", "vip"].</param>
/// <param name="Notes">Notas internas, de la más nueva a la más vieja.</param>
/// <param name="MarketingConsent">Si acepta recibir marketing.</param>
/// <param name="MarketingConsentAt">Cuándo cambió el consentimiento por última vez, en UTC; null si nunca cambió.</param>
/// <param name="OrdersCount">Cantidad de órdenes registradas, en cualquier estado.</param>
/// <param name="TotalSpent">Suma de las órdenes paid, shipped y delivered. Las canceladas y reembolsadas no cuentan. Ejemplo: 241524.00.</param>
/// <param name="LastOrderAt">Fecha de la compra más reciente en UTC; null si no tiene órdenes.</param>
/// <param name="CreatedAt">Fecha de alta en UTC.</param>
/// <param name="UpdatedAt">Fecha del último cambio en UTC.</param>
public sealed record CustomerDetailResponse(
    long Id, string Email, string? FirstName, string? LastName, string? Phone, string Status,
    IReadOnlyDictionary<string, string> Tracking, IReadOnlyList<AddressResponse> Addresses,
    IReadOnlyList<string> Tags, IReadOnlyList<NoteResponse> Notes,
    bool MarketingConsent, DateTimeOffset? MarketingConsentAt,
    int OrdersCount, decimal TotalSpent, DateTimeOffset? LastOrderAt,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>Cliente en un listado.</summary>
/// <param name="Id">Identificador del cliente.</param>
/// <param name="Email">Email normalizado.</param>
/// <param name="FirstName">Nombre.</param>
/// <param name="LastName">Apellido.</param>
/// <param name="Status">"active" o "blocked".</param>
/// <param name="OrdersCount">Cantidad de órdenes registradas, en cualquier estado. Ejemplo: 7.</param>
/// <param name="TotalSpent">Suma de las órdenes paid, shipped y delivered, igual que en la ficha. Ejemplo: 2480000.00.</param>
/// <param name="LastOrderAt">Fecha de la compra más reciente en UTC; null si no tiene órdenes.</param>
/// <param name="CreatedAt">Fecha de alta en UTC.</param>
public sealed record CustomerSummaryResponse(
    long Id, string Email, string? FirstName, string? LastName, string Status,
    int OrdersCount, decimal TotalSpent, DateTimeOffset? LastOrderAt, DateTimeOffset CreatedAt);
