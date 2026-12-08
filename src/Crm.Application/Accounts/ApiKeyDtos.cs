namespace Crm.Application;

/// <summary>Datos para crear una API key.</summary>
/// <param name="Name">Para qué se usa. Obligatorio, de 1 a 100 caracteres. Ejemplo: "Tienda en línea".</param>
/// <param name="ReadOnly">Si es true, la key solo permite consultas GET. Opcional, false por defecto. Ejemplo: true.</param>
public sealed record CreateApiKeyRequest(string? Name, bool ReadOnly = false);

/// <summary>API key recién creada.</summary>
/// <param name="Id">Identificador de la key. Ejemplo: 4.</param>
/// <param name="Name">Nombre guardado. Ejemplo: "Tienda en línea".</param>
/// <param name="Prefix">Primeros 12 caracteres, para reconocerla en el listado. Ejemplo: "crm_Q2xhdmVT".</param>
/// <param name="ReadOnly">Si solo permite consultas GET.</param>
/// <param name="ApiKey">Key en claro. Solo aparece en esta respuesta y no se puede recuperar después. Ejemplo: "crm_Q2xhdmVTZWNyZXRh...".</param>
/// <param name="CreatedAt">Fecha de creación.</param>
public sealed record CreatedApiKeyResponse(long Id, string Name, string Prefix, bool ReadOnly, string ApiKey, DateTimeOffset CreatedAt);

/// <summary>API key de la empresa, sin el secreto.</summary>
/// <param name="Id">Identificador de la key. Ejemplo: 4.</param>
/// <param name="Name">Para qué se usa. Ejemplo: "Tienda en línea".</param>
/// <param name="Prefix">Primeros 12 caracteres de la key. Ejemplo: "crm_Q2xhdmVT".</param>
/// <param name="ReadOnly">Si solo permite consultas GET.</param>
/// <param name="Revoked">Si ya no sirve para entrar.</param>
/// <param name="LastUsedAt">Último uso. Null si nunca se usó.</param>
/// <param name="LastUsedIp">IP desde la que se usó la última vez (IPv4 o IPv6). Null si nunca se usó. Ejemplo: "203.0.113.5".</param>
/// <param name="CreatedByUserId">Usuario que la creó. Null en la clave inicial del alta.</param>
/// <param name="CreatedAt">Fecha de creación.</param>
public sealed record ApiKeyResponse(
    long Id, string Name, string Prefix, bool ReadOnly, bool Revoked, DateTimeOffset? LastUsedAt, string? LastUsedIp,
    long? CreatedByUserId, DateTimeOffset CreatedAt);
