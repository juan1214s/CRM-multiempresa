# Etiquetas y notas

Las etiquetas clasifican clientes ("vip", "mayorista") y sirven para buscarlos. Las notas son comentarios internos del equipo sobre un cliente. Ambas se ven en el detalle del cliente y cada cambio queda en su línea de tiempo.

Todas las rutas exigen `X-Api-Key`. Los errores tienen el cuerpo `{ "title": "...", "status": 400, "traceId": "..." }`. Cada API key y cada sesión tienen un límite de peticiones por minuto: al superarlo, cualquier ruta responde 429 con el encabezado `Retry-After` (ver [límite de peticiones](../arquitectura.md#límite-de-peticiones)).

---

## POST /api/customers/{id}/tags

### Para qué sirve
Pone una etiqueta a un cliente, creándola en la empresa si no existía.

### Autenticación
`X-Api-Key`.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `name` | string | sí | De 1 a 60 caracteres. Se quitan los espacios de los lados y se guarda en minúsculas. |

### Respuesta de éxito: 200 OK
Las etiquetas del cliente, en orden alfabético.

```json
["mayorista", "vip"]
```

### Errores

| Código | Cuándo |
|---|---|
| 400 | Nombre vacío o de más de 60 caracteres, o JSON mal formado. |
| 401 | API key ausente, desconocida o revocada. |
| 404 | El cliente no existe, está borrado o pertenece a otra empresa. |
| 409 | Dos peticiones simultáneas intentaron crear la misma etiqueta nueva; basta con reintentar. |

### Eventos que levanta
`customer.tag_added` con `{ "tag": "vip" }`, solo si el cliente no tenía la etiqueta.

### Ejemplo

```bash
curl -s -X POST http://localhost:5207/api/customers/1/tags \
  -H "X-Api-Key: $API_KEY" -H "Content-Type: application/json" \
  -d '{"name": "VIP"}'
```

### Por qué es así
- **Idempotente.** Poner dos veces la misma etiqueta responde lo mismo y no registra un segundo evento. Quien integra con la API (por ejemplo, una tienda que reintenta) no tiene que comprobar antes si el cliente ya la tenía.
- **200 y no 201.** La ruta no siempre crea algo: a veces la etiqueta ya estaba. Responder con el estado final del cliente evita ese caso dudoso.
- **La etiqueta se crea al vuelo.** Decidí no tener una ruta aparte para crear etiquetas: obligaría a dos llamadas para algo que el equipo hace al momento. La etiqueta es de la empresa, así que la segunda vez que alguien escribe "vip" se reutiliza la misma fila.
- **Siempre en minúsculas.** Sin esto, "VIP", "Vip" y "vip" serían tres etiquetas y la búsqueda por etiqueta perdería clientes.

---

## DELETE /api/customers/{id}/tags/{name}

### Para qué sirve
Quita una etiqueta a un cliente.

### Autenticación
`X-Api-Key`.

### Petición

| Parámetro | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `id` (en la URL) | entero | sí | Id de un cliente de la empresa. |
| `name` (en la URL) | string | sí | De 1 a 60 caracteres, sin distinguir mayúsculas. |

### Respuesta de éxito: 204 No Content
Sin cuerpo.

### Errores

| Código | Cuándo |
|---|---|
| 400 | Nombre de más de 60 caracteres. |
| 401 | API key ausente, desconocida o revocada. |
| 404 | El cliente no existe, está borrado o pertenece a otra empresa. |

### Eventos que levanta
`customer.tag_removed` con `{ "tag": "vip" }`, solo si el cliente tenía la etiqueta.

### Ejemplo

```bash
curl -i -X DELETE http://localhost:5207/api/customers/1/tags/vip -H "X-Api-Key: $API_KEY"
```

### Por qué es así
- **Idempotente también al quitar.** Quitar una etiqueta que el cliente no tiene responde 204: el estado final que pidió quien llama ya se cumple.
- **La etiqueta sigue existiendo.** Solo se borra la unión con el cliente. La etiqueta de la empresa queda para usarla con otros clientes y sigue apareciendo en `GET /api/tags`.

---

## GET /api/tags

### Para qué sirve
Lista las etiquetas de la empresa.

### Autenticación
`X-Api-Key`.

### Petición
No tiene cuerpo ni parámetros.

### Respuesta de éxito: 200 OK

```json
[
  { "id": 1, "name": "mayorista", "createdAt": "2026-12-02T01:06:36.368971+00:00" },
  { "id": 2, "name": "vip", "createdAt": "2026-12-02T01:06:40.120000+00:00" }
]
```

### Errores

| Código | Cuándo |
|---|---|
| 401 | API key ausente, desconocida o revocada. |

### Eventos que levanta
Ninguno.

### Ejemplo

```bash
curl -s http://localhost:5207/api/tags -H "X-Api-Key: $API_KEY"
```

### Por qué es así
- **Sin paginar.** Una empresa tiene decenas de etiquetas, no miles; paginar solo complicaría a quien arma un selector.
- **Cada empresa ve solo las suyas.** `Tag` implementa `IAccountScoped`, así que el filtro global la aísla igual que a los clientes.

---

## POST /api/customers/{id}/notes

### Para qué sirve
Agrega una nota interna a un cliente.

### Autenticación
`X-Api-Key`.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `body` | string | sí | De 1 a 5000 caracteres. Se quitan los espacios de los lados. |
| `author` | string | no | Máximo 100 caracteres. |

### Respuesta de éxito: 201 Created

```json
{
  "id": 1,
  "body": "Pidió factura a nombre de la empresa",
  "author": "laura",
  "createdAt": "2026-12-02T01:06:36.5758334+00:00"
}
```

### Errores

| Código | Cuándo |
|---|---|
| 400 | `body` vacío o de más de 5000 caracteres, `author` de más de 100, o JSON mal formado. |
| 401 | API key ausente, desconocida o revocada. |
| 404 | El cliente no existe, está borrado o pertenece a otra empresa. |

### Eventos que levanta
`customer.note_added` con `noteId`, `body` y `author`.

### Ejemplo

```bash
curl -s -X POST http://localhost:5207/api/customers/1/notes \
  -H "X-Api-Key: $API_KEY" -H "Content-Type: application/json" \
  -d '{"body": "Pidió factura a nombre de la empresa", "author": "laura"}'
```

### Por qué es así
- **`author` es texto libre.** Todavía no hay usuarios con login (está fuera de alcance), así que no puedo saber quién escribe. Cuando existan, este campo se llenará con el usuario autenticado en vez de con lo que envíe el cliente.
- **Las notas no se editan ni se borran.** Son un registro de lo que el equipo supo en su momento; si algo cambió, se escribe otra nota.
- **La nota entra por el cliente.** `CustomerNote` no tiene un `Create` público: solo `Customer.AddNote` la crea, y así la nota y su evento siempre van juntos.
