# Tareas

Una tarea es un pendiente del equipo sobre un cliente: llamarlo, enviarle una cotización, revisar un reclamo. Cada tarea pertenece a un cliente y su creación y su cierre aparecen en la línea de tiempo de ese cliente.

Todas las rutas exigen `X-Api-Key`. Los errores tienen el cuerpo `{ "title": "...", "status": 400, "traceId": "..." }`. Cada API key y cada sesión tienen un límite de peticiones por minuto: al superarlo, cualquier ruta responde 429 con el encabezado `Retry-After` (ver [límite de peticiones](../arquitectura.md#límite-de-peticiones)).

---

## POST /api/tasks

### Para qué sirve
Crea una tarea abierta sobre un cliente.

### Autenticación
`X-Api-Key`.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `customerId` | entero | sí | Cliente de la empresa que no esté borrado. |
| `title` | string | sí | De 1 a 300 caracteres. Se quitan los espacios de los lados. |
| `dueAt` | fecha ISO 8601 con zona | no | Se guarda en UTC. Puede estar en el pasado. |
| `assignedTo` | string | no | Máximo 100 caracteres, texto libre. |

### Respuesta de éxito: 201 Created
Encabezado `Location: /api/tasks/1`.

```json
{
  "id": 1,
  "customerId": 8,
  "title": "Llamar para confirmar dirección",
  "dueAt": "2026-12-10T15:00:00+00:00",
  "status": "open",
  "assignedTo": "laura",
  "createdAt": "2026-12-02T01:11:41.3177901+00:00",
  "completedAt": null
}
```

### Errores

| Código | Cuándo |
|---|---|
| 400 | `title` vacío o de más de 300 caracteres, `assignedTo` de más de 100, fecha mal formada o JSON mal formado. |
| 401 | API key ausente, desconocida o revocada. |
| 404 | El cliente no existe, está borrado o pertenece a otra empresa. |

### Eventos que levanta
`task.created` con `taskId`, `title`, `dueAt` y `assignedTo`. Aparece en la línea de tiempo del cliente.

### Ejemplo

```bash
curl -s -X POST http://localhost:5207/api/tasks \
  -H "X-Api-Key: $API_KEY" -H "Content-Type: application/json" \
  -d '{"customerId": 8, "title": "Llamar para confirmar dirección", "dueAt": "2026-12-10T10:00:00-05:00", "assignedTo": "laura"}'
```

### Por qué es así
- **La tarea hereda la cuenta del cliente.** `CrmTask.Create` recibe el cliente ya cargado, no su Id. Como el cliente se carga con el filtro global, es imposible crear una tarea sobre un cliente de otra empresa o borrado: el servicio responde 404 antes de llegar al dominio.
- **La fecha se guarda en UTC.** Llega con zona horaria (`-05:00`) y la convierto a UTC. Postgres guarda `timestamptz` en UTC de todos modos, y Npgsql exige offset cero; convertirla en el dominio deja claro dónde ocurre.
- **Fechas pasadas permitidas.** A veces el equipo registra algo que debió hacerse ayer. Rechazarlo obligaría a inventar una fecha falsa.
- **Aggregate propio, fuera de `Customer`.** Las tareas se listan y se completan sin tocar al cliente. Si vivieran dentro de `Customer`, cada operación sobre el cliente cargaría todas sus tareas.

---

## GET /api/tasks

### Para qué sirve
Lista las tareas de la empresa, lo que vence antes primero.

### Autenticación
`X-Api-Key`.

### Petición

| Parámetro | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `customerId` | entero | no | Solo tareas de ese cliente. |
| `status` | string | no | `open` o `done`, sin distinguir mayúsculas. |
| `page` | entero | no | Empieza en 1. Por defecto 1. |
| `pageSize` | entero | no | Por defecto 20. Un valor mayor que 100 se reduce a 100. |

### Respuesta de éxito: 200 OK

```json
{
  "items": [
    { "id": 1, "customerId": 8, "title": "Llamar para confirmar dirección", "dueAt": "2026-12-10T15:00:00+00:00", "status": "open", "assignedTo": "laura", "createdAt": "2026-12-02T01:11:41.3177901+00:00", "completedAt": null }
  ],
  "page": 1,
  "pageSize": 20,
  "total": 1
}
```

### Errores

| Código | Cuándo |
|---|---|
| 400 | `status` distinto de `open` o `done`; `customerId`, `page` o `pageSize` no son números. |
| 401 | API key ausente, desconocida o revocada. |

### Eventos que levanta
Ninguno.

### Ejemplo

```bash
curl -s "http://localhost:5207/api/tasks?customerId=8&status=open" -H "X-Api-Key: $API_KEY"
```

### Por qué es así
- **Ordenadas por vencimiento.** La pregunta habitual es "¿qué tengo que hacer primero?". Las tareas sin fecha van al final porque no tienen urgencia declarada. El orden coincide con el índice `(account_id, status, due_at)` del esquema.
- **`customerId` de otra empresa da lista vacía, no 404.** Aquí es un filtro, no un recurso: filtrar por un cliente que no ves simplemente no encuentra nada. Comprobar el cliente costaría una consulta extra sin aportar información.

---

## POST /api/tasks/{id}/complete

### Para qué sirve
Marca una tarea como completada.

### Autenticación
`X-Api-Key`.

### Petición
`id` en la URL. No tiene cuerpo.

### Respuesta de éxito: 200 OK
La tarea con `status: "done"` y `completedAt` con la fecha de cierre.

### Errores

| Código | Cuándo |
|---|---|
| 400 | La tarea ya estaba completada. |
| 401 | API key ausente, desconocida o revocada. |
| 404 | La tarea no existe o pertenece a otra empresa. |

### Eventos que levanta
`task.completed` con `taskId` y `title`. Aparece en la línea de tiempo del cliente.

### Ejemplo

```bash
curl -s -X POST http://localhost:5207/api/tasks/1/complete -H "X-Api-Key: $API_KEY"
```

### Por qué es así
- **Completar dos veces es un error, a diferencia de bloquear dos veces.** Bloquear describe un estado deseado ("que quede bloqueado"), así que repetirlo es inofensivo. Completar describe un hecho que ocurre una vez: si alguien lo intenta de nuevo, probablemente ve datos viejos o hubo un doble clic, y conviene avisarle en vez de ocultarlo.
- **No se reabre ni se borra.** Si una tarea se cerró por error, se crea otra. Así el historial no se contradice.
