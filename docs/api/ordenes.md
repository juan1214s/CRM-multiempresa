# Órdenes y consentimiento

Las órdenes son registros de compras que ya ocurrieron en la tienda en línea. La tienda las envía por API; el CRM no cobra, no envía y no maneja inventario. Solo recuerda qué compró cada cliente y cómo avanzó cada orden.

Todas las rutas exigen `X-Api-Key`. Los errores tienen el cuerpo `{ "title": "...", "status": 400, "traceId": "..." }`.

---

## POST /api/orders

### Para qué sirve
Registra una orden con sus ítems. Si la tienda reenvía una orden que ya estaba registrada, devuelve la existente sin duplicarla.

### Autenticación
`X-Api-Key`.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `customerId` | entero | sí | Cliente de la empresa que no esté borrado. |
| `externalId` | string | sí | Id de la orden en la tienda. Máximo 100 caracteres. Único por empresa. |
| `status` | string | no | `pending` (por defecto), `paid`, `shipped`, `delivered`, `cancelled` o `refunded`. |
| `currency` | string | sí | ISO 4217. Debe ser la moneda de la empresa (se fija al crearla, `USD` por defecto). |
| `items` | arreglo | sí | Al menos un ítem. |
| `items[].sku` | string | sí | Máximo 64 caracteres. |
| `items[].productName` | string | sí | Máximo 250 caracteres. |
| `items[].unitPrice` | decimal | sí | Mayor o igual a 0. |
| `items[].quantity` | entero | sí | Mayor que 0. |
| `subtotal` | decimal | no | Si se envía, debe ser la suma de `unitPrice × quantity` de los ítems. |
| `tax` | decimal | no | Mayor o igual a 0. Por defecto 0. |
| `shippingCost` | decimal | no | Mayor o igual a 0. Por defecto 0. |
| `discountTotal` | decimal | no | Mayor o igual a 0. Por defecto 0. |
| `total` | decimal | sí | Debe ser `subtotal + tax + shippingCost − discountTotal`, y no negativo. |
| `paymentReference` | string | no | Id del pago en la pasarela. Máximo 100 caracteres. Nunca datos de tarjeta. |
| `placedAt` | fecha ISO 8601 con zona | sí | Momento de la compra en la tienda. Se guarda en UTC. |

Todos los montos se redondean a 2 decimales con `MidpointRounding.AwayFromZero` antes de validar.

### Respuesta de éxito
**201 Created** si la orden es nueva, con `Location: /api/orders/1`. **200 OK** si ese `externalId` ya estaba registrado en la empresa; el cuerpo es la orden guardada.

```json
{
  "id": 1,
  "customerId": 9,
  "externalId": "SHOP-10045",
  "status": "paid",
  "currency": "COP",
  "subtotal": 99800.00,
  "tax": 18962.00,
  "shippingCost": 12000.00,
  "discountTotal": 10000.00,
  "total": 120762.00,
  "paymentReference": "pay_8f2k1",
  "placedAt": "2026-12-01T23:30:00+00:00",
  "items": [
    { "sku": "CAM-AZ-M", "productName": "Camiseta azul M", "unitPrice": 49900.00, "quantity": 2, "lineTotal": 99800.00 }
  ]
}
```

### Errores

| Código | Cuándo |
|---|---|
| 400 | Los totales no cuadran; la moneda no es la de la empresa; no hay ítems; una cantidad no es mayor que 0; un monto es negativo; el estado no existe; falta un campo obligatorio o el JSON está mal formado. |
| 401 | API key ausente, desconocida o revocada. |
| 404 | El cliente no existe, está borrado o pertenece a otra empresa. |

### Eventos que levanta
`order.created` con `orderId`, `externalId`, `status`, `currency`, `total` y la cantidad de ítems, solo cuando la orden es nueva. Aparece en la línea de tiempo del cliente. Un reenvío no genera evento.

### Ejemplo

```bash
curl -i -X POST http://localhost:5207/api/orders \
  -H "X-Api-Key: $API_KEY" -H "Content-Type: application/json" \
  -d '{
    "customerId": 9, "externalId": "SHOP-10045", "status": "paid", "currency": "COP",
    "items": [{"sku": "CAM-AZ-M", "productName": "Camiseta azul M", "unitPrice": 49900, "quantity": 2}],
    "tax": 18962, "shippingCost": 12000, "discountTotal": 10000, "total": 120762,
    "paymentReference": "pay_8f2k1", "placedAt": "2026-12-01T18:30:00-05:00"
  }'
```

### Por qué es así
- **Idempotencia por `externalId`.** Una tienda que no recibe respuesta (timeout, corte de red) no sabe si la orden llegó, así que reintenta. Si cada reintento creara una orden, el cliente aparecería con compras duplicadas y su total gastado inflado. Con `externalId` único por empresa, reenviar es seguro: la segunda vez respondo 200 con la orden que ya tenía, sin evento.
- **El reenvío no se vuelve a validar.** Si ese `externalId` ya existe, devuelvo la orden guardada aunque el cuerpo nuevo traiga otros datos. Un reintento debe tener una respuesta estable; los cambios de estado van por `POST /api/orders/{id}/status`.
- **También en la carrera.** Si dos reintentos llegan a la vez, ambos pasan la comprobación inicial y el índice único `(account_id, external_id)` rechaza el segundo. En vez de responder 409, leo la orden que ganó y respondo 200: para la tienda sigue siendo un reintento.
- **`decimal`, nunca `double`.** En `double`, `0.1 + 0.2` no es `0.3`, y en dinero un centavo de diferencia hace que un total no cuadre. La base usa `numeric(12,2)` por lo mismo.
- **Redondeo `AwayFromZero`.** El redondeo por defecto de .NET es el bancario (`2.345 → 2.34`); el que espera una persona al leer una factura es `2.345 → 2.35`.
- **Valido los totales aunque la tienda ya los calculó.** Si la tienda tiene un error, prefiero rechazar la orden a guardar un total que no cuadra con sus ítems. La base también lo exige con un `CHECK`.
- **La moneda es la de la empresa.** Sumar órdenes en COP con órdenes en USD daría un total gastado sin sentido. Una moneda por empresa mantiene correctos los totales sin manejar tipos de cambio.
- **El nombre del producto es una foto.** No hay tabla de productos: guardo el nombre tal como se vendió. Si mañana la tienda renombra el producto, la orden sigue diciendo lo que el cliente compró.
- **Cualquier estado inicial.** Cuando la orden llega, ya pudo avanzar en la tienda (por ejemplo, ya está pagada), así que no obligo a empezar en `pending`.

---

## GET /api/orders

### Para qué sirve
Lista las órdenes de la empresa, de la compra más reciente a la más antigua.

### Autenticación
`X-Api-Key`.

### Petición

| Parámetro | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `customerId` | entero | no | Solo órdenes de ese cliente. |
| `status` | string | no | Uno de los seis estados. |
| `page` | entero | no | Empieza en 1. Por defecto 1. |
| `pageSize` | entero | no | Por defecto 20. Un valor mayor que 100 se reduce a 100. |

### Respuesta de éxito: 200 OK

```json
{
  "items": [
    { "id": 1, "customerId": 9, "externalId": "SHOP-10045", "status": "paid", "currency": "COP", "total": 120762.00, "placedAt": "2026-12-01T23:30:00+00:00" }
  ],
  "page": 1,
  "pageSize": 20,
  "total": 1
}
```

### Errores

| Código | Cuándo |
|---|---|
| 400 | Estado desconocido; `customerId`, `page` o `pageSize` no son números. |
| 401 | API key ausente, desconocida o revocada. |

### Eventos que levanta
Ninguno.

### Ejemplo

```bash
curl -s "http://localhost:5207/api/orders?status=paid&page=1" -H "X-Api-Key: $API_KEY"
```

### Por qué es así
- **El listado no trae ítems.** Para una lista basta con el total y el estado; los ítems están en el detalle. Así el listado no carga una tabla entera de líneas que nadie va a mirar.

---

## GET /api/orders/{id}

### Para qué sirve
Devuelve una orden con todos sus ítems.

### Autenticación
`X-Api-Key`.

### Petición
`id` en la URL. No tiene cuerpo.

### Respuesta de éxito: 200 OK
El mismo formato que la respuesta de `POST /api/orders`.

### Errores

| Código | Cuándo |
|---|---|
| 401 | API key ausente, desconocida o revocada. |
| 404 | La orden no existe o pertenece a otra empresa. |

### Eventos que levanta
Ninguno.

### Ejemplo

```bash
curl -s http://localhost:5207/api/orders/1 -H "X-Api-Key: $API_KEY"
```

### Por qué es así
- **404 y no 403 para una orden ajena.** `Order` implementa `IAccountScoped`, así que el filtro global la oculta a las demás empresas. Igual que con los clientes, no confirmo que el Id exista en otra cuenta.

---

## GET /api/customers/{id}/orders

### Para qué sirve
Lista las órdenes de un cliente, de la más reciente a la más antigua.

### Autenticación
`X-Api-Key`.

### Petición

| Parámetro | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `id` (en la URL) | entero | sí | Cliente de la empresa. |
| `page` | entero | no | Empieza en 1. Por defecto 1. |
| `pageSize` | entero | no | Por defecto 20. Máximo 100. |

### Respuesta de éxito: 200 OK
Mismo formato que `GET /api/orders`.

### Errores

| Código | Cuándo |
|---|---|
| 400 | `page` o `pageSize` no son números. |
| 401 | API key ausente, desconocida o revocada. |
| 404 | El cliente no existe, está borrado o pertenece a otra empresa. |

### Eventos que levanta
Ninguno.

### Ejemplo

```bash
curl -s http://localhost:5207/api/customers/9/orders -H "X-Api-Key: $API_KEY"
```

### Por qué es así
- **404 si el cliente no es tuyo.** A diferencia de `GET /api/orders?customerId=`, aquí el cliente es parte de la ruta, es decir, un recurso. Por eso compruebo que exista y respondo 404 en vez de una lista vacía.

---

## POST /api/orders/{id}/status

### Para qué sirve
Cambia el estado de una orden respetando las transiciones válidas.

### Autenticación
`X-Api-Key`.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `status` | string | sí | Estado destino; debe ser una transición permitida desde el estado actual. |

Transiciones permitidas:

| Desde | Hacia |
|---|---|
| `pending` | `paid`, `cancelled` |
| `paid` | `shipped`, `cancelled`, `refunded` |
| `shipped` | `delivered`, `refunded` |
| `delivered` | `refunded` |
| `cancelled` | ninguno (final) |
| `refunded` | ninguno (final) |

### Respuesta de éxito: 200 OK
La orden con su estado nuevo.

### Errores

| Código | Cuándo |
|---|---|
| 400 | Transición no permitida (incluido pasar al mismo estado) o estado desconocido. |
| 401 | API key ausente, desconocida o revocada. |
| 404 | La orden no existe o pertenece a otra empresa. |

### Eventos que levanta
`order.status_changed` con `orderId`, `externalId`, `from` y `to`. Aparece en la línea de tiempo del cliente.

### Ejemplo

```bash
curl -s -X POST http://localhost:5207/api/orders/1/status \
  -H "X-Api-Key: $API_KEY" -H "Content-Type: application/json" \
  -d '{"status": "shipped"}'
```

### Por qué es así
- **La máquina de estados es una tabla.** Las transiciones viven en un diccionario en `OrderStatusRules`, no en `if` repartidos. Se lee de un vistazo, coincide con la tabla de arriba, y una prueba recorre las 36 combinaciones posibles.
- **`cancelled` y `refunded` son finales.** Una orden cancelada que "vuelve" a pagada sería en realidad una compra nueva, y debe llegar como otra orden.
- **El evento guarda `from` y `to`.** Con solo el estado nuevo, el historial no podría responder "¿estaba pagada antes de reembolsarse?".

---

## PUT /api/customers/{id}/consent

### Para qué sirve
Fija si el cliente acepta recibir marketing.

### Autenticación
`X-Api-Key`.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `marketingConsent` | booleano | sí | `true` o `false`. |

### Respuesta de éxito: 200 OK
El cliente con `marketingConsent` y `marketingConsentAt` actualizados, en el formato del detalle.

### Errores

| Código | Cuándo |
|---|---|
| 400 | El JSON está mal formado o el valor no es booleano. |
| 401 | API key ausente, desconocida o revocada. |
| 404 | El cliente no existe, está borrado o pertenece a otra empresa. |

### Eventos que levanta
`customer.consent_changed` con `from`, `to` y `at`, solo si el valor cambió.

### Ejemplo

```bash
curl -s -X PUT http://localhost:5207/api/customers/9/consent \
  -H "X-Api-Key: $API_KEY" -H "Content-Type: application/json" \
  -d '{"marketingConsent": true}'
```

### Por qué es así
- **Guardo la fecha y dejo un evento.** El consentimiento de marketing tiene valor legal: ante un reclamo hay que poder mostrar cuándo aceptó o retiró el permiso. El evento conserva además el valor anterior.
- **El mismo valor no genera evento.** Si la tienda reenvía `true` en cada compra, el historial no debe llenarse de "aceptó marketing" repetidos: el cliente no cambió de opinión.

---

## Resumen de compras en el detalle del cliente

`GET /api/customers/{id}` incluye:

| Campo | Qué es |
|---|---|
| `ordersCount` | Cantidad de órdenes, en cualquier estado. |
| `totalSpent` | Suma de las órdenes `paid`, `shipped` y `delivered`. Las `pending`, `cancelled` y `refunded` no cuentan. |
| `lastOrderAt` | Fecha de la compra más reciente. |
| `marketingConsent` | Si acepta recibir marketing. |
| `marketingConsentAt` | Cuándo cambió el consentimiento por última vez. |

El resumen se calcula con una sola consulta agregada en la base (`count`, `sum ... FILTER (WHERE status IN (...))` y `max`), nunca cargando las órdenes en memoria. `GET /api/customers` acepta además el filtro `minSpent`; la razón de cómo está hecho está en [`docs/decisiones.md`](../decisiones.md).
