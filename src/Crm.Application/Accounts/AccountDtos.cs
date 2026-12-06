namespace Crm.Application;

/// <summary>Datos para dar de alta una empresa.</summary>
/// <param name="Name">Nombre de la empresa. Obligatorio, de 1 a 200 caracteres. Ejemplo: "Tienda Aurora".</param>
/// <param name="Currency">Moneda ISO 4217 de 3 letras. Opcional, USD por defecto. Ejemplo: "COP".</param>
/// <param name="OwnerEmail">Email del primer usuario, que será administrador de la empresa. Obligatorio y único en todo el sistema. Ejemplo: "dueno@tienda.com".</param>
public sealed record CreateAccountRequest(string Name, string? Currency = null, string? OwnerEmail = null);

/// <summary>Empresa recién creada con su API key y la invitación de su primer administrador.</summary>
/// <param name="AccountId">Identificador de la empresa. Ejemplo: 1.</param>
/// <param name="Name">Nombre guardado, sin espacios a los lados.</param>
/// <param name="Currency">Moneda de la empresa. Ejemplo: "USD".</param>
/// <param name="ApiKey">API key en claro, llamada "Clave inicial". Solo aparece en esta respuesta y no se puede recuperar después. Ejemplo: "crm_Q2xhdmVTZWNyZXRh...".</param>
/// <param name="OwnerInvitation">Invitación del primer administrador. Se entrega a esa persona para que fije su contraseña.</param>
public sealed record CreateAccountResponse(long AccountId, string Name, string Currency, string ApiKey, InvitationResponse OwnerInvitation);

/// <summary>Empresa dueña de la API key o de la sesión usada en la petición.</summary>
/// <param name="AccountId">Identificador de la empresa. Ejemplo: 1.</param>
/// <param name="Name">Nombre de la empresa. Ejemplo: "Tienda Aurora".</param>
/// <param name="Currency">Moneda de la empresa. Ejemplo: "USD".</param>
/// <param name="User">Usuario de la sesión. Null cuando la petición llega con una API key.</param>
public sealed record CurrentAccountResponse(long AccountId, string Name, string Currency, CurrentUserResponse? User = null);
