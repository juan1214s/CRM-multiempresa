namespace Crm.Application;

/// <summary>Ítem de una orden, tal como se vendió en la tienda.</summary>
/// <param name="Sku">Código del producto en la tienda. Obligatorio, máximo 64 caracteres. Ejemplo: "CAM-AZ-M".</param>
/// <param name="ProductName">Nombre del producto al momento de la compra. Obligatorio, máximo 250 caracteres. Ejemplo: "Camiseta azul talla M".</param>
/// <param name="UnitPrice">Precio unitario, mayor o igual a 0. Se redondea a 2 decimales (AwayFromZero). Ejemplo: 49900.00.</param>
/// <param name="Quantity">Cantidad, mayor que 0. Ejemplo: 2.</param>
public sealed record OrderItemRequest(string Sku, string ProductName, decimal UnitPrice, int Quantity);

/// <summary>Orden que envía la tienda.</summary>
/// <param name="CustomerId">Cliente de la empresa que hizo la compra. Ejemplo: 42.</param>
/// <param name="ExternalId">Id de la orden en la tienda. Obligatorio, máximo 100 caracteres, único por empresa. Reenviarlo devuelve la orden ya registrada. Ejemplo: "SHOP-10045".</param>
/// <param name="Status">Estado actual en la tienda: pending, paid, shipped, delivered, cancelled o refunded. Por defecto pending.</param>
/// <param name="Currency">Moneda ISO 4217; debe ser la de la empresa. Ejemplo: "COP".</param>
/// <param name="Items">Ítems de la orden. Al menos uno.</param>
/// <param name="Subtotal">Suma de los ítems. Opcional; si se envía, debe coincidir con la suma calculada. Ejemplo: 99800.00.</param>
/// <param name="Tax">Impuestos, mayor o igual a 0. Por defecto 0. Ejemplo: 18962.00.</param>
/// <param name="ShippingCost">Costo de envío, mayor o igual a 0. Por defecto 0. Ejemplo: 12000.00.</param>
/// <param name="DiscountTotal">Descuentos, mayor o igual a 0. Por defecto 0. Ejemplo: 10000.00.</param>
/// <param name="Total">Total cobrado. Debe ser subtotal + tax + shippingCost - discountTotal. Ejemplo: 120762.00.</param>
/// <param name="PaymentReference">Id del pago en la pasarela. Opcional, máximo 100 caracteres. Nunca datos de tarjeta. Ejemplo: "pay_8f2k1".</param>
/// <param name="PlacedAt">Momento de la compra en la tienda, con zona horaria. Ejemplo: "2026-12-01T18:30:00-05:00".</param>
public sealed record CreateOrderRequest(
    long CustomerId,
    string ExternalId,
    string? Status,
    string Currency,
    IReadOnlyList<OrderItemRequest>? Items,
    decimal? Subtotal,
    decimal Tax,
    decimal ShippingCost,
    decimal DiscountTotal,
    decimal Total,
    string? PaymentReference,
    DateTimeOffset PlacedAt);

/// <summary>Nuevo estado de la orden.</summary>
/// <param name="Status">pending, paid, shipped, delivered, cancelled o refunded. Debe ser una transición permitida desde el estado actual.</param>
public sealed record ChangeOrderStatusRequest(string Status);

/// <summary>Filtros del listado de órdenes. Todos opcionales y combinados con Y.
/// Los filtros por datos del cliente incluyen las órdenes de clientes borrados: siguen siendo ventas reales.</summary>
/// <param name="Q">Búsqueda rápida: solo dígitos busca por id del cliente; con "@", por email del cliente que contenga el texto; si no, por apellido que lo contenga. Máximo 100 caracteres. Ejemplo: "gomez".</param>
/// <param name="CustomerId">Solo las órdenes de este cliente. Ejemplo: 9.</param>
/// <param name="ExternalId">Número de la orden en la tienda, exacto. Ejemplo: "SHOP-10045".</param>
/// <param name="PaymentReference">Id del pago en la pasarela, exacto. Ejemplo: "pay_8f2k1".</param>
/// <param name="FirstName">El nombre del cliente contiene este texto, sin distinguir mayúsculas. Máximo 100 caracteres. Ejemplo: "ana".</param>
/// <param name="LastName">El apellido del cliente contiene este texto, sin distinguir mayúsculas. Máximo 100 caracteres. Ejemplo: "gómez".</param>
/// <param name="Email">El email del cliente contiene este texto, sin distinguir mayúsculas. Máximo 100 caracteres. Ejemplo: "@tienda.com".</param>
/// <param name="Phone">El teléfono del cliente contiene estos dígitos; se ignoran espacios, guiones y signos. Ejemplo: "300 123".</param>
/// <param name="Status">Uno o varios estados separados por coma: pending, paid, shipped, delivered, cancelled, refunded. Ejemplo: "paid,shipped".</param>
/// <param name="PlacedFrom">Compradas desde este momento (incluido). ISO 8601 con zona. Ejemplo: "2026-12-01T00:00:00-05:00".</param>
/// <param name="PlacedTo">Compradas antes de este momento (excluido). Ejemplo: "2026-12-08T00:00:00-05:00".</param>
/// <param name="UpdatedFrom">Modificadas desde este momento (incluido).</param>
/// <param name="UpdatedTo">Modificadas antes de este momento (excluido).</param>
/// <param name="Page">Página, empezando en 1. Por defecto 1.</param>
/// <param name="PageSize">Tamaño de página. Por defecto 20, máximo 100.</param>
public sealed record OrderSearchRequest(
    string? Q = null,
    long? CustomerId = null,
    string? ExternalId = null,
    string? PaymentReference = null,
    string? FirstName = null,
    string? LastName = null,
    string? Email = null,
    string? Phone = null,
    string? Status = null,
    DateTimeOffset? PlacedFrom = null,
    DateTimeOffset? PlacedTo = null,
    DateTimeOffset? UpdatedFrom = null,
    DateTimeOffset? UpdatedTo = null,
    int? Page = null,
    int? PageSize = null);

/// <summary>Ítem de una orden.</summary>
/// <param name="Sku">Código del producto.</param>
/// <param name="ProductName">Nombre al momento de la compra.</param>
/// <param name="UnitPrice">Precio unitario.</param>
/// <param name="Quantity">Cantidad.</param>
/// <param name="LineTotal">unitPrice × quantity.</param>
public sealed record OrderItemResponse(string Sku, string ProductName, decimal UnitPrice, int Quantity, decimal LineTotal);

/// <summary>Orden con sus ítems.</summary>
/// <param name="Id">Identificador en el CRM.</param>
/// <param name="CustomerId">Cliente que compró.</param>
/// <param name="ExternalId">Id de la orden en la tienda.</param>
/// <param name="Status">Estado actual.</param>
/// <param name="Currency">Moneda.</param>
/// <param name="Subtotal">Suma de los ítems.</param>
/// <param name="Tax">Impuestos.</param>
/// <param name="ShippingCost">Costo de envío.</param>
/// <param name="DiscountTotal">Descuentos.</param>
/// <param name="Total">Total cobrado.</param>
/// <param name="PaymentReference">Id del pago en la pasarela.</param>
/// <param name="PlacedAt">Momento de la compra en UTC.</param>
/// <param name="Items">Ítems de la orden.</param>
public sealed record OrderResponse(
    long Id, long CustomerId, string ExternalId, string Status, string Currency,
    decimal Subtotal, decimal Tax, decimal ShippingCost, decimal DiscountTotal, decimal Total,
    string? PaymentReference, DateTimeOffset PlacedAt, IReadOnlyList<OrderItemResponse> Items);

/// <summary>Orden en un listado, sin ítems.</summary>
/// <param name="Id">Identificador en el CRM.</param>
/// <param name="CustomerId">Cliente que compró.</param>
/// <param name="ExternalId">Id de la orden en la tienda.</param>
/// <param name="Status">Estado actual.</param>
/// <param name="Currency">Moneda.</param>
/// <param name="Total">Total cobrado.</param>
/// <param name="PlacedAt">Momento de la compra en UTC.</param>
/// <param name="UpdatedAt">Último cambio de la orden (por ejemplo, de estado) en UTC.</param>
/// <param name="CustomerEmail">Email actual del cliente. Ejemplo: "ana@correo.com".</param>
/// <param name="CustomerName">Nombre y apellido actuales del cliente. Null si no tiene ninguno. Ejemplo: "Ana Gómez".</param>
/// <param name="CustomerDeleted">true si el cliente fue borrado: la orden se conserva como historial de ventas.</param>
public sealed record OrderSummaryResponse(
    long Id, long CustomerId, string ExternalId, string Status, string Currency, decimal Total, DateTimeOffset PlacedAt,
    DateTimeOffset UpdatedAt, string CustomerEmail, string? CustomerName, bool CustomerDeleted);

/// <summary>Consentimiento de marketing del cliente.</summary>
/// <param name="MarketingConsent">true si acepta recibir marketing; false si no.</param>
public sealed record SetConsentRequest(bool MarketingConsent);
