# Clientes

Un cliente es una persona que atiende una empresa. Todas las rutas exigen `X-Api-Key` y solo ven clientes de la empresa dueña de esa key que no estén borrados.

> **Nota para Windows:** si un `curl` con tildes (por ejemplo `"Medellín"`) responde 400 por JSON inválido, es la terminal enviando el texto en otra codificación. Guarda el cuerpo en un archivo UTF-8 y envíalo con `--data-binary @archivo.json`.

Todos los errores tienen el cuerpo `{ "title": "...", "status": 400 }`.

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
Lista los clientes de la empresa, del más nuevo al más viejo.

### Autenticación
`X-Api-Key`.

### Petición

| Parámetro | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `page` | entero | no | Empieza en 1. Por defecto 1. |
| `pageSize` | entero | no | Por defecto 20. Un valor mayor que 100 se reduce a 100. |

Los filtros de búsqueda (`text`, `tag`, `status` y tracking) llegan en el paso 4.

### Respuesta de éxito: 200 OK

```json
{
  "items": [
    { "id": 2, "email": "luis@correo.com", "firstName": null, "lastName": null, "status": "active", "createdAt": "2026-12-02T00:50:00+00:00" }
  ],
  "page": 1,
  "pageSize": 20,
  "total": 1
}
```

### Errores

| Código | Cuándo |
|---|---|
| 400 | `page` o `pageSize` no son números. |
| 401 | API key ausente, desconocida o revocada. |

### Eventos que levanta
Ninguno.

### Ejemplo

```bash
curl -s "http://localhost:5207/api/customers?page=1&pageSize=20" -H "X-Api-Key: $API_KEY"
```

### Por qué es así
- **Recorto `pageSize` en vez de rechazarlo.** El límite de 100 protege a la base; pedir 500 no es un error de quien llama, así que le devuelvo 100 y lo indico en `pageSize`.
- **Ordeno por fecha y luego por Id.** Si dos clientes se crean en el mismo instante, el Id desempata. Así un cliente no salta de una página a otra entre dos consultas.
- **Devuelvo `total`.** Le permite a una interfaz mostrar "página 2 de 7" sin pedir todo.

---

## GET /api/customers/{id}

### Para qué sirve
Devuelve el detalle de un cliente con su tracking y sus direcciones.

### Autenticación
`X-Api-Key`.

### Petición
`id` en la URL. No tiene cuerpo.

### Respuesta de éxito: 200 OK
Mismo formato que la respuesta de `POST /api/customers`, con las direcciones en `addresses`.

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
