namespace Crm.Application;

/// <summary>Datos para dar de alta una empresa.</summary>
/// <param name="Name">Nombre de la empresa. Obligatorio, de 1 a 200 caracteres. Ejemplo: "Tienda Aurora".</param>
/// <param name="Currency">Moneda ISO 4217 de 3 letras. Opcional, USD por defecto. Ejemplo: "COP".</param>
public sealed record CreateAccountRequest(string Name, string? Currency = null);

/// <summary>Empresa recién creada con su API key.</summary>
/// <param name="AccountId">Identificador de la empresa. Ejemplo: 1.</param>
/// <param name="Name">Nombre guardado, sin espacios a los lados.</param>
/// <param name="Currency">Moneda de la empresa. Ejemplo: "USD".</param>
/// <param name="ApiKey">API key en claro. Solo aparece en esta respuesta y no se puede recuperar después. Ejemplo: "crm_Q2xhdmVTZWNyZXRh...".</param>
public sealed record CreateAccountResponse(long AccountId, string Name, string Currency, string ApiKey);

/// <summary>Empresa dueña de la API key usada en la petición.</summary>
/// <param name="AccountId">Identificador de la empresa. Ejemplo: 1.</param>
/// <param name="Name">Nombre de la empresa. Ejemplo: "Tienda Aurora".</param>
/// <param name="Currency">Moneda de la empresa. Ejemplo: "USD".</param>
public sealed record CurrentAccountResponse(long AccountId, string Name, string Currency);
