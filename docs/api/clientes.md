# Clientes

Un cliente es una persona que atiende una empresa. Todas las rutas exigen `X-Api-Key` y solo ven clientes de la empresa dueña de esa key que no estén borrados. Cada API key y cada sesión tienen un límite de peticiones por minuto: al superarlo, cualquier ruta responde 429 con el encabezado `Retry-After` (ver [límite de peticiones](../arquitectura.md#límite-de-peticiones)).

> **Nota para Windows:** si un `curl` con tildes (por ejemplo `"Medellín"`) responde 400 por JSON inválido, es la terminal enviando el texto en otra codificación. Guarda el cuerpo en un archivo UTF-8 y envíalo con `--data-binary @archivo.json`.

Todos los errores tienen el cuerpo `{ "title": "...", "status": 400, "traceId": "..." }`.

---

## POST /api/customers

### Para qué sirve
Registra un cliente en la empresa de la API key.

### Autenticación
`X-Api-Key`.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `email` | string | sí | Máximo 320 caracteres, formato `algo@dominio.tld`. Se guarda sin espacios y en minúsculas. Único por empresa entre clientes no borrados. |
| `firstName` | string | no | Máximo 100 caracteres. |
| `lastName` | string | no | Máximo 100 caracteres. |
| `phone` | string | no | Máximo 30 caracteres, texto libre. |
| `tracking` | objeto | no | Máximo 20 claves de 1 a 50 caracteres; cada valor hasta 500 caracteres. |

### Respuesta de éxito: 201 Created
Encabezado `Location: /api/customers/1`.

```json
{
  "id": 1,
  "email": "ana@correo.com",
  "firstName": "Ana",
  "lastName": null,
  "phone": null,
  "status": "active",
  "tracking": { "utm_source": "instagram" },
  "addresses": [],
  "tags": [],
  "notes": [],
  "marketingConsent": false,
  "marketingConsentAt": null,
  "ordersCount": 0,
  "totalSpent": 0,
  "lastOrderAt": null,
  "createdAt": "2026-12-02T00:44:50.502467+00:00",
  "updatedAt": "2026-12-02T00:44:50.502467+00:00"
}
```

### Errores

| Código | Cuándo |
|---|---|
| 400 | Email vacío, mal formado o demasiado largo; nombre, apellido o teléfono demasiado largos; tracking con más de 20 claves o con claves o valores fuera de límite; JSON mal formado. |
| 401 | API key ausente, desconocida o revocada. |
| 409 | Ya existe un cliente no borrado con ese email en la empresa. |

### Eventos que levanta
`customer.created` con el email, el nombre y el apellido. A partir del paso 3 se guarda en la línea de tiempo del cliente, y a partir del paso 8 genera entregas de webhook.

### Ejemplo

```bash
curl -i -X POST http://localhost:5207/api/customers \
  -H "X-Api-Key: $API_KEY" \
  -H "Content-Type: application/json" \
  -d '{"email": " Ana@Correo.com ", "firstName": "Ana", "tracking": {"utm_source": "instagram"}}'
```

### Por qué es así
- **Normalizo el email antes de comparar.** `Ana@Correo.com` y `ana@correo.com` son el mismo buzón en la práctica. Si no normalizara, el mismo cliente quedaría registrado dos veces y la unicidad no serviría de nada.
- **La unicidad se valida dos veces.** El servicio pregunta primero si el email existe, para dar un mensaje claro. Pero dos peticiones simultáneas podrían pasar las dos esa comprobación, así que la última palabra la tiene el índice único parcial de Postgres (`WHERE deleted_at IS NULL`). Si salta, el error 23505 también se traduce a 409.
- **La validación del email es simple a propósito.** Una regex completa del RFC 5322 rechaza emails reales y acepta basura. Compruebo lo mínimo (algo, arroba, dominio con punto). La única validación definitiva es enviar un correo, y eso queda fuera del alcance.
- **El tracking es jsonb con límites.** Cada campaña trae claves distintas (`utm_source`, `gclid`…), así que una columna por clave no escala. Lo guardo como jsonb y lo limito a 20 claves para que nadie lo use como un almacén sin fondo.

---

## GET /api/customers

### Para qué sirve
Busca clientes de la empresa con filtros opcionales, del más nuevo al más viejo.

### Autenticación
`X-Api-Key`.

### Petición
Todos los filtros son opcionales y se combinan con Y.

| Parámetro | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `text` | string | no | Busca dentro del email, el nombre y el apellido a la vez, sin distinguir mayúsculas. Máximo 100 caracteres. |
| `q` | string | no | Búsqueda rápida, la misma del listado de órdenes. Solo dígitos: id del cliente. Con `@`: el email contiene el texto. Si no: el apellido lo contiene. Máximo 100 caracteres. |
| `firstName` | string | no | El nombre contiene el texto, sin distinguir mayúsculas. Máximo 100 caracteres. |
| `lastName` | string | no | El apellido contiene el texto. Máximo 100 caracteres. |
| `email` | string | no | El email contiene el texto. Máximo 100 caracteres. |
| `phone` | string | no | El teléfono contiene esos dígitos; se ignoran espacios, guiones, paréntesis y `+` en los dos lados. Debe tener al menos un dígito. |
| `tag` | string | no | Nombre de etiqueta, sin distinguir mayúsculas. |
| `status` | string | no | `active` o `blocked`. |
| `marketingConsent` | boolean | no | `true`: solo quienes aceptan marketing. `false`: solo quienes no. |
| `trackingKey` | string | con `trackingValue` | Clave de tracking. |
| `trackingValue` | string | con `trackingKey` | Valor exacto de esa clave. |
| `createdFrom` / `createdTo` | fecha ISO 8601 con zona | no | Fecha de alta: desde (incluido) / antes de (excluido). |
| `updatedFrom` / `updatedTo` | fecha ISO 8601 con zona | no | Último cambio del cliente: perfil, etiquetas, tracking, consentimiento o direcciones. |
| `lastOrderFrom` / `lastOrderTo` | fecha ISO 8601 con zona | no | Fecha de la orden más reciente, en cualquier estado. Un cliente sin órdenes no entra. |
| `minSpent` | decimal | no | Total gastado mínimo, incluido (órdenes `paid`, `shipped` y `delivered`). No negativo. |
| `maxSpent` | decimal | no | Total gastado máximo, incluido. No negativo ni menor que `minSpent`. Un cliente sin compras gastó 0. |
| `page` | entero | no | Empieza en 1. Por defecto 1. |
| `pageSize` | entero | no | Por defecto 20. Un valor mayor que 100 se reduce a 100. |

### Respuesta de éxito: 200 OK

```json
{
  "items": [
    {
      "id": 2, "email": "luis@correo.com", "firstName": null, "lastName": null, "status": "active",
      "ordersCount": 3, "totalSpent": 241524.00, "lastOrderAt": "2026-12-03T15:20:00+00:00",
      "createdAt": "2026-12-02T00:50:00+00:00"
    }
  ],
  "page": 1,
  "pageSize": 20,
  "total": 1
}
```

### Errores

| Código | Cuándo |
|---|---|
| 400 | `status` distinto de `active` o `blocked`; `trackingKey` sin `trackingValue` o al revés; `minSpent` o `maxSpent` negativos, o `minSpent` mayor que `maxSpent`; un texto vacío o de más de 100 caracteres; `phone` sin dígitos; un rango de fechas invertido o vacío (`from` igual a `to`); `marketingConsent` distinto de `true`/`false`; una fecha, `page` o `pageSize` sin formato válido. |
| 401 | API key ausente, desconocida o revocada. |

### Eventos que levanta
Ninguno.

### Ejemplo

```bash
curl -s "http://localhost:5207/api/customers?tag=vip&trackingKey=utm_source&trackingValue=instagram&page=1&pageSize=20" \
  -H "X-Api-Key: $API_KEY"

# Aceptan marketing y no compran desde el 1 de septiembre (hora de Bogotá)
curl -s "http://localhost:5207/api/customers?marketingConsent=true&lastOrderTo=2026-09-01T00%3A00%3A00-05%3A00" \
  -H "X-Api-Key: $API_KEY"

# Creados esta semana con gasto entre 100.000 y 500.000
curl -s "http://localhost:5207/api/customers?createdFrom=2026-12-07T00%3A00%3A00-05%3A00&minSpent=100000&maxSpent=500000" \
  -H "X-Api-Key: $API_KEY"
```

### Por qué es así
- **Cada filtro es una especificación.** `CustomerTextSpecification`, `CustomerStatusSpecification` y `CustomerTagSpecification` viven en el dominio; el servicio arma la consulta sumándolas con `And`, empezando por `All`, que no filtra nada. Agregar un filtro nuevo es escribir una clase, sin tocar el repositorio.
- **Devuelven una `Expression` y no un `Func`.** EF Core solo traduce a SQL un árbol de expresión. Con un `Func`, la condición se ejecutaría en memoria después de traer todos los clientes de la base.
- **El filtro por tracking vive en Infrastructure.** Usa `EF.Functions.JsonContains`, que se traduce a `tracking_json @> '{"utm_source":"instagram"}'` y aprovecha el índice GIN `jsonb_path_ops` del esquema. Es una función de Npgsql, así que el dominio no puede conocerla. Application la pide a través del puerto `ICustomerSpecifications` y la combina con las demás sin saber que existe Postgres.
- **Los mismos filtros que en órdenes.** `q`, los campos sueltos y los rangos de fecha usan las mismas especificaciones (`CustomerQuickSearch`, `CustomerFirstNameSpecification`…, `DateRange`) que `GET /api/orders`: una búsqueda se comporta igual en las dos pantallas. `text` se mantiene para quien ya lo usa.
- **Última compra con `MAX(placed_at)`.** Es la orden más reciente en cualquier estado, igual que `lastOrderAt` en la respuesta, para que el filtro y la columna digan lo mismo. Es una subconsulta correlacionada sobre `ix_orders_customer(customer_id, placed_at DESC)`, como `minSpent`. Sirve para "no compran desde hace 90 días": `lastOrderTo` con esa fecha.
- **Sin compras, el gasto es 0.** Por eso `maxSpent=200` incluye a quien nunca compró: es la respuesta correcta a "gastaron como mucho 200".
- **`trackingKey` y `trackingValue` van juntos.** Una clave sin valor podría significar "tiene esa clave con cualquier valor", pero la guía define la búsqueda por pareja exacta. Prefiero rechazarlo con 400 a adivinar.
- **`minSpent` es una subconsulta.** Suma las órdenes de cada cliente dentro del mismo `WHERE`, así que se combina con los demás filtros y con la paginación. Por qué elegí una subconsulta y no un `JOIN` está en [`docs/decisiones.md`](../decisiones.md).
- **Rechazo `status=1`.** `Enum.TryParse` acepta números y lo interpretaría como `blocked`. Solo acepto los nombres.
- **Recorto `pageSize` en vez de rechazarlo.** El límite de 100 protege a la base; pedir 500 no es un error de quien llama, así que le devuelvo 100 y lo indico en `pageSize`.
- **Ordeno por fecha y luego por Id.** Si dos clientes se crean en el mismo instante, el Id desempata. Así un cliente no salta de una página a otra entre dos consultas.
- **Devuelvo `total`.** Le permite a una interfaz mostrar "página 2 de 7" sin pedir todo.
- **Cada cliente trae su resumen de compras.** `ordersCount`, `totalSpent` y `lastOrderAt` se calculan igual que en la ficha (`totalSpent` solo suma `paid`, `shipped` y `delivered`). Para toda la página es una sola consulta agrupada por cliente, no una por cliente: una página de 100 cuesta lo mismo que una de 1. Así una interfaz puede mostrar el gasto en el listado sin abrir cada ficha.

---

## GET /api/customers/{id}

### Para qué sirve
Devuelve el detalle de un cliente con su tracking, direcciones, etiquetas y notas.

### Autenticación
`X-Api-Key`.

### Petición
`id` en la URL. No tiene cuerpo.

### Respuesta de éxito: 200 OK
Mismo formato que la respuesta de `POST /api/customers`: direcciones en `addresses`, nombres de etiquetas en `tags` (orden alfabético), notas en `notes` (de la más nueva a la más vieja), el consentimiento de marketing y el resumen de compras (`ordersCount`, `totalSpent`, `lastOrderAt`), explicado en [`ordenes.md`](ordenes.md).

### Errores

| Código | Cuándo |
|---|---|
| 401 | API key ausente, desconocida o revocada. |
| 404 | El cliente no existe, está borrado o pertenece a otra empresa. |

### Eventos que levanta
Ninguno.

### Ejemplo

```bash
curl -s http://localhost:5207/api/customers/1 -H "X-Api-Key: $API_KEY"
```

### Por qué es así
- **404 y no 403 para clientes de otra empresa.** Un 403 confirmaría que el Id existe, solo que es ajeno. Con eso alguien podría recorrer Ids y contar cuántos clientes tienen las demás empresas. Con 404, un cliente ajeno y uno inexistente son indistinguibles.
- **El aislamiento no depende de que yo me acuerde.** No hay un `WHERE account_id = ...` en cada consulta. El DbContext aplica un filtro global a toda entidad que implementa `IAccountScoped`. Si mañana agrego una entidad con cuenta, queda aislada sin escribir nada más. Si nadie se autenticó, la cuenta vale 0 y el filtro no devuelve nada.

---

## PUT /api/customers/{id}

### Para qué sirve
Cambia el nombre, el apellido y el teléfono del cliente.

### Autenticación
`X-Api-Key`.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `firstName` | string | no | Máximo 100 caracteres. |
| `lastName` | string | no | Máximo 100 caracteres. |
| `phone` | string | no | Máximo 30 caracteres. |

Es un reemplazo completo: un campo ausente o vacío queda en `null`.

### Respuesta de éxito: 200 OK
El cliente actualizado, con el formato del detalle.

### Errores

| Código | Cuándo |
|---|---|
| 400 | Algún campo supera su límite, o el JSON está mal formado. |
| 401 | API key ausente, desconocida o revocada. |
| 404 | El cliente no existe, está borrado o pertenece a otra empresa. |

### Eventos que levanta
`customer.updated` con los valores de antes y de después, solo si algo cambió. Enviar los mismos datos no registra nada.

### Ejemplo

```bash
curl -s -X PUT http://localhost:5207/api/customers/1 \
  -H "X-Api-Key: $API_KEY" -H "Content-Type: application/json" \
  -d '{"firstName": "Ana María", "lastName": "Gómez", "phone": "+57 300 123 4567"}'
```

### Por qué es así
- **El email no se cambia por aquí.** Es la identidad del cliente y lo que hace única la fila. Cambiarlo merece su propia ruta, con su propia validación de unicidad.
- **PUT es un reemplazo.** Así la petición dice exactamente cómo debe quedar el perfil, sin ambigüedad sobre si un campo ausente significa "no tocar" o "borrar".
- **Sin cambios no hay evento.** La línea de tiempo cuenta lo que pasó; un guardado sin cambios no es un hecho y solo añadiría ruido.

---

## PUT /api/customers/{id}/tracking

### Para qué sirve
Reemplaza el tracking completo del cliente.

### Autenticación
`X-Api-Key`.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `tracking` | objeto | sí | Máximo 20 claves de 1 a 50 caracteres; cada valor hasta 500 caracteres. `{}` deja el tracking vacío. |

### Respuesta de éxito: 200 OK
El cliente con el tracking nuevo, con el formato del detalle.

### Errores

| Código | Cuándo |
|---|---|
| 400 | Más de 20 claves, una clave vacía o demasiado larga, un valor demasiado largo, o JSON mal formado. |
| 401 | API key ausente, desconocida o revocada. |
| 404 | El cliente no existe, está borrado o pertenece a otra empresa. |

### Eventos que levanta
`customer.tracking_updated` con el tracking completo, solo si el contenido cambió.

### Ejemplo

```bash
curl -s -X PUT http://localhost:5207/api/customers/1/tracking \
  -H "X-Api-Key: $API_KEY" -H "Content-Type: application/json" \
  -d '{"tracking": {"utm_source": "google", "utm_campaign": "navidad"}}'
```

### Por qué es así
- **Reemplazo completo y no mezcla.** Si fuera una mezcla, no habría forma de borrar una clave sin una ruta extra. Con un reemplazo, quien llama envía el estado final y no hay ambigüedad.
- **Comparo el contenido, no el texto.** Postgres devuelve el jsonb con su propio formato (`{"gclid": "abc"}`, con espacio), así que comparar el texto guardado con el nuevo daba "cambió" aunque fuera idéntico, y registraba un evento falso. Una prueba de integración lo detectó. Ahora serializo ambos con las mismas reglas (claves ordenadas) antes de comparar.

---

## POST /api/customers/{id}/block y POST /api/customers/{id}/unblock

### Para qué sirve
Bloquea a un cliente (estado `blocked`) o lo vuelve a activar (estado `active`).

### Autenticación
`X-Api-Key`.

### Petición
`id` en la URL. No tiene cuerpo.

### Respuesta de éxito: 200 OK
El cliente con su estado nuevo, con el formato del detalle.

### Errores

| Código | Cuándo |
|---|---|
| 401 | API key ausente, desconocida o revocada. |
| 404 | El cliente no existe, está borrado o pertenece a otra empresa. |

### Eventos que levanta
`customer.blocked` o `customer.unblocked` con el estado nuevo, solo si el estado cambió.

### Ejemplo

```bash
curl -s -X POST http://localhost:5207/api/customers/1/block -H "X-Api-Key: $API_KEY"
curl -s -X POST http://localhost:5207/api/customers/1/unblock -H "X-Api-Key: $API_KEY"
```

### Por qué es así
- **Dos rutas de acción y no un `PUT` del estado.** Bloquear es una decisión de negocio con nombre propio, y así se lee en la API, en Swagger y en la línea de tiempo. Un `PUT { "status": "blocked" }` mezclaría el cambio de estado con la edición del perfil.
- **Repetir no hace nada.** Bloquear a un cliente ya bloqueado responde 200 con el mismo estado y no registra otro evento: el historial cuenta hechos, no clics.
- **Bloquear no borra.** El cliente sigue visible y con su historial. El bloqueo es una marca que las demás partes (por ejemplo, la tienda) pueden consultar para decidir.

---

## DELETE /api/customers/{id}

### Para qué sirve
Borra un cliente de forma lógica.

### Autenticación
`X-Api-Key`.

### Petición
`id` en la URL. No tiene cuerpo.

### Respuesta de éxito: 204 No Content
Sin cuerpo.

### Errores

| Código | Cuándo |
|---|---|
| 401 | API key ausente, desconocida o revocada. |
| 404 | El cliente no existe, ya estaba borrado o pertenece a otra empresa. |

### Eventos que levanta
`customer.deleted` con el email.

### Ejemplo

```bash
curl -i -X DELETE http://localhost:5207/api/customers/1 -H "X-Api-Key: $API_KEY"
```

### Por qué es así
- **Borrado lógico.** Marco `deleted_at` en vez de borrar la fila. El historial del cliente, sus notas y, más adelante, sus órdenes, siguen siendo verdad aunque el cliente ya no esté activo: borrar la fila los dejaría sin dueño o los arrastraría en cascada.
- **El email queda libre.** El índice único solo cuenta clientes no borrados, así que la persona puede volver a registrarse. El registro viejo sigue en la base con su propio Id.
- **Borrar dos veces da 404.** Para la API, un cliente borrado ya no existe. Responder 204 otra vez daría a entender que había algo que borrar.

---

## POST /api/customers/{id}/addresses

### Para qué sirve
Agrega una dirección de envío o de facturación al cliente.

### Autenticación
`X-Api-Key`.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `type` | string | sí | `shipping` o `billing`, sin distinguir mayúsculas. |
| `line1` | string | sí | Máximo 200 caracteres. |
| `line2` | string | no | Máximo 200 caracteres. |
| `city` | string | sí | Máximo 100 caracteres. |
| `state` | string | no | Máximo 100 caracteres. |
| `postalCode` | string | no | Máximo 20 caracteres. |
| `country` | string | sí | ISO 3166 de 2 letras. Se pasa a mayúsculas. |
| `isDefault` | booleano | no | Por defecto `false`. |

### Respuesta de éxito: 201 Created

```json
{
  "id": 1,
  "type": "shipping",
  "line1": "Calle 10 # 43-12",
  "line2": null,
  "city": "Medellín",
  "state": null,
  "postalCode": null,
  "country": "CO",
  "isDefault": true
}
```

### Errores

| Código | Cuándo |
|---|---|
| 400 | Tipo distinto de `shipping` o `billing`, campo obligatorio vacío, país que no son 2 letras, campo demasiado largo o JSON mal formado. |
| 401 | API key ausente, desconocida o revocada. |
| 404 | El cliente no existe, está borrado o pertenece a otra empresa. |

### Eventos que levanta
`customer.address_added` con el tipo, la ciudad, el país y si quedó por defecto.

### Ejemplo

```bash
cat > direccion.json <<'JSON'
{"type": "shipping", "line1": "Calle 10 # 43-12", "city": "Medellín", "country": "co", "isDefault": true}
JSON
curl -s -X POST http://localhost:5207/api/customers/1/addresses \
  -H "X-Api-Key: $API_KEY" -H "Content-Type: application/json" \
  --data-binary @direccion.json
```

### Por qué es así
- **La dirección se agrega a través del cliente.** La regla "una sola dirección por defecto por tipo" necesita ver todas las direcciones del cliente a la vez. Por eso `Address` no tiene un `Create` público: solo `Customer.AddAddress` puede crearla y, al marcar una por defecto, quitarle la marca a la anterior del mismo tipo.
- **El país en ISO de 2 letras.** "Colombia", "colombia" y "COL" serían el mismo país escrito de tres formas. Un código fijo permite filtrar y agrupar sin limpiar datos después.
