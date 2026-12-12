# Órdenes y consentimiento

Las órdenes son registros de compras que ya ocurrieron en la tienda en línea. La tienda las envía por API; el CRM no cobra, no envía y no maneja inventario. Solo recuerda qué compró cada cliente y cómo avanzó cada orden.

Todas las rutas exigen `X-Api-Key`. Los errores tienen el cuerpo `{ "title": "...", "status": 400, "traceId": "..." }`. Cada API key y cada sesión tienen un límite de peticiones por minuto: al superarlo, cualquier ruta responde 429 con el encabezado `Retry-After` (ver [límite de peticiones](../arquitectura.md#límite-de-peticiones)).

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
Lista y filtra las órdenes de la empresa, de la compra más reciente a la más antigua. Cada orden trae el email y el nombre del cliente que compró.

### Autenticación
`X-Api-Key`.

### Petición

Todos los filtros son opcionales y se combinan con Y.

| Parámetro | Tipo | Cómo filtra | Ejemplo |
|---|---|---|---|
| `q` | string | Búsqueda rápida. Solo dígitos: id del cliente. Con `@`: el email del cliente contiene el texto. Si no: el apellido lo contiene. Máximo 100 caracteres. | `gomez`, `ana@`, `42` |
| `customerId` | entero | Solo órdenes de ese cliente. | `9` |
| `externalId` | string | Número de la orden en la tienda, **exacto**. Máximo 100 caracteres. | `SHOP-10045` |
| `paymentReference` | string | Id del pago en la pasarela, **exacto**. Máximo 100 caracteres. | `pay_8f2k1` |
| `firstName` | string | El nombre del cliente **contiene** el texto, sin distinguir mayúsculas. Máximo 100 caracteres. | `ana` |
| `lastName` | string | El apellido del cliente contiene el texto. Máximo 100 caracteres. | `gómez` |
| `email` | string | El email del cliente contiene el texto. Máximo 100 caracteres. | `@tienda.com` |
| `phone` | string | El teléfono del cliente contiene esos dígitos. Se ignoran espacios, guiones, paréntesis y `+` en los dos lados. Debe tener al menos un dígito. | `300 123` |
| `status` | string | Uno o varios estados separados por coma. | `paid,shipped` |
| `placedFrom` | fecha ISO 8601 con zona | Compradas **desde** este momento (incluido). | `2026-12-01T00:00:00-05:00` |
| `placedTo` | fecha ISO 8601 con zona | Compradas **antes** de este momento (excluido). | `2026-12-08T00:00:00-05:00` |
| `updatedFrom` | fecha ISO 8601 con zona | Modificadas desde este momento (incluido). | |
| `updatedTo` | fecha ISO 8601 con zona | Modificadas antes de este momento (excluido). | |
| `page` | entero | Empieza en 1. Por defecto 1. | |
| `pageSize` | entero | Por defecto 20. Un valor mayor que 100 se reduce a 100. | |

En la URL, `+` y `@` deben ir codificados (`%2B`, `%40`): `?placedFrom=2026-12-01T00%3A00%3A00-05%3A00`.

### Respuesta de éxito: 200 OK

```json
{
  "items": [
    { "id": 1, "customerId": 9, "externalId": "SHOP-10045", "status": "paid", "currency": "COP", "total": 120762.00,
      "placedAt": "2026-12-01T23:30:00+00:00", "updatedAt": "2026-12-02T14:10:00+00:00",
      "customerEmail": "ana@correo.com", "customerName": "Ana Gómez", "customerDeleted": false }
  ],
  "page": 1,
  "pageSize": 20,
  "total": 1
}
```

| Campo | Descripción |
|---|---|
| `updatedAt` | Último cambio de la orden (por ejemplo, de estado), en UTC. |
| `customerEmail`, `customerName` | Los datos **actuales** del cliente, leídos de `customers` al consultar. `customerName` es nombre y apellido, o null si no tiene ninguno. |
| `customerDeleted` | true si el cliente fue borrado. La orden se sigue mostrando: es una venta real. |

### Errores

| Código | Cuándo |
|---|---|
| 400 | Un estado no existe; `placedFrom` no es anterior a `placedTo` (o lo mismo con `updated`); un texto está vacío o supera su largo máximo; `phone` no tiene dígitos; una fecha, `customerId`, `page` o `pageSize` no tienen formato válido. |
| 401 | API key ausente, desconocida o revocada. |

Un filtro sin resultados responde 200 con `items` vacío, no 404.

### Eventos que levanta
Ninguno.

### Ejemplos

```bash
# Pagadas o enviadas de la primera semana de diciembre (hora de Bogotá)
curl -s "http://localhost:5207/api/orders?status=paid,shipped&placedFrom=2026-12-01T00%3A00%3A00-05%3A00&placedTo=2026-12-08T00%3A00%3A00-05%3A00" \
  -H "X-Api-Key: $API_KEY"

# Una orden por su número en la tienda, o por el id del pago
curl -s "http://localhost:5207/api/orders?externalId=SHOP-10045" -H "X-Api-Key: $API_KEY"
curl -s "http://localhost:5207/api/orders?paymentReference=pay_8f2k1" -H "X-Api-Key: $API_KEY"

# Las órdenes de quien tenga "gómez" en el apellido
curl -s "http://localhost:5207/api/orders?q=g%C3%B3mez" -H "X-Api-Key: $API_KEY"
```

### Por qué es así
- **El listado no trae ítems.** Para una lista basta con el total y el estado; los ítems están en el detalle. Así el listado no carga una tabla entera de líneas que nadie va a mirar.
- **El cliente viene en cada orden, sin copiarlo a `orders`.** El email y el nombre se leen de `customers` con una sola consulta por página. Antes, el dashboard pedía cada cliente aparte (hasta 25 peticiones más por página). Y si el cliente cambia su email, todas sus órdenes muestran el nuevo: no hay dos copias que se desincronicen.
- **Rangos `[from, to)`.** El inicio cuenta y el final no. Así "del 1 al 8" y "del 8 al 15" no cuentan dos veces lo que pasó el 8 a las 00:00, y un día entero se pide como `[día, día siguiente)`. Las fechas llevan su zona: el dashboard decide qué es "hoy" para quien mira, y la API compara el instante en UTC.
- **`externalId` y `paymentReference` exactos.** Se copian y pegan desde la tienda o la pasarela. Una coincidencia parcial ("SHOP-1") traería SHOP-10, SHOP-100… y confundiría más de lo que ayuda. Exactos, además, usan índice.
- **Órdenes de clientes borrados incluidas.** Borrar un cliente lo saca del listado de clientes, pero sus compras siguen siendo ventas reales que deben salir en reportes y búsquedas. La subconsulta apaga solo el filtro de borrado; el de empresa se mantiene.
- **Nombres y teléfonos sin índice.** Las búsquedas parciales recorren los clientes de la empresa. Va bien hasta decenas de miles; si un día se vuelve lento, el paso siguiente es un índice trigram (`pg_trgm`). Ver el [roadmap](../roadmap.md).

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
