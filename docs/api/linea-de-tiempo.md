# Línea de tiempo

La línea de tiempo es el historial de todo lo que le pasa a un cliente. Cada cambio deja un evento en la tabla `events`, en la misma transacción que el cambio, y ese evento nunca se modifica.

Todos los errores tienen el cuerpo `{ "title": "...", "status": 404, "traceId": "..." }`. Cada API key y cada sesión tienen un límite de peticiones por minuto: al superarlo, cualquier ruta responde 429 con el encabezado `Retry-After` (ver [límite de peticiones](../arquitectura.md#límite-de-peticiones)).

---

## GET /api/customers/{id}/timeline

### Para qué sirve
Devuelve el historial de un cliente, lo más nuevo primero.

### Autenticación
`X-Api-Key`.

### Petición

| Parámetro | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `id` (en la URL) | entero | sí | Id de un cliente de la empresa. |
| `page` | entero | no | Empieza en 1. Por defecto 1. |
| `pageSize` | entero | no | Por defecto 20. Un valor mayor que 100 se reduce a 100. |

### Respuesta de éxito: 200 OK

```json
{
  "items": [
    {
      "id": 2,
      "type": "customer.updated",
      "data": {
        "before": { "firstName": "Marta", "lastName": null, "phone": null },
        "after": { "firstName": "Marta Lucia", "lastName": null, "phone": "300" }
      },
      "createdAt": "2026-12-02T00:52:29.719616+00:00"
    },
    {
      "id": 1,
      "type": "customer.created",
      "data": { "email": "marta@correo.com", "firstName": "Marta", "lastName": null },
      "createdAt": "2026-12-02T00:52:29.515052+00:00"
    }
  ],
  "page": 1,
  "pageSize": 20,
  "total": 2
}
```

Tipos que existen hoy:

| Tipo | Cuándo | `data` |
|---|---|---|
| `customer.created` | Alta del cliente | `email`, `firstName`, `lastName` |
| `customer.updated` | Cambio de nombre, apellido o teléfono | `before` y `after` con los tres campos |
| `customer.tracking_updated` | Cambio del tracking | `tracking` completo |
| `customer.address_added` | Nueva dirección | `addressId`, `type`, `city`, `country`, `isDefault` |
| `customer.note_added` | Nueva nota | `noteId`, `body`, `author` |
| `customer.tag_added` | Etiqueta puesta (solo si no la tenía) | `tag` |
| `customer.tag_removed` | Etiqueta quitada (solo si la tenía) | `tag` |
| `customer.blocked` | Bloqueo (solo si estaba activo) | `status` |
| `customer.unblocked` | Desbloqueo (solo si estaba bloqueado) | `status` |
| `customer.deleted` | Borrado lógico | `email` |
| `task.created` | Nueva tarea sobre el cliente | `taskId`, `title`, `dueAt`, `assignedTo` |
| `task.completed` | Tarea completada | `taskId`, `title` |
| `customer.consent_changed` | Cambio del consentimiento de marketing | `from`, `to`, `at` |
| `order.created` | Orden nueva (no en un reenvío) | `orderId`, `externalId`, `status`, `currency`, `total`, `items` |
| `order.status_changed` | Cambio de estado de una orden | `orderId`, `externalId`, `from`, `to` |

### Errores

| Código | Cuándo |
|---|---|
| 400 | `page` o `pageSize` no son números. |
| 401 | API key ausente, desconocida o revocada. |
| 404 | El cliente no existe, está borrado o pertenece a otra empresa. |

### Eventos que levanta
Ninguno: leer el historial no es un hecho del cliente.

### Ejemplo

```bash
curl -s "http://localhost:5207/api/customers/4/timeline?page=1&pageSize=20" -H "X-Api-Key: $API_KEY"
```

### Por qué es así
- **El evento se guarda en la misma transacción que el cambio.** Si guardara el cambio y después, aparte, el evento, un fallo entre ambos dejaría un cliente sin historial. Al revés sería peor: un evento (y, desde el paso 8, un webhook) de algo que nunca se guardó. Con una sola transacción es todo o nada. Es el patrón *outbox*: la tabla `events` es a la vez el historial y la bandeja de salida de los webhooks.
- **Por qué el DbContext guarda dos veces.** El evento `customer.created` necesita el Id del cliente, y ese Id lo genera Postgres al insertar. Por eso guardo primero el cambio, luego creo los eventos con el Id ya asignado, y guardo otra vez antes del commit. Si el segundo guardado falla, el rollback deshace también el primero; tengo una prueba que fuerza esa falla y comprueba que no queda ni el cliente ni su evento.
- **Los eventos de dominio son perezosos.** Cuando el cliente levanta `customer.created`, todavía no tiene Id. Por eso `DomainEvent` recibe funciones y no valores: el payload y el `CustomerId` se calculan después del primer guardado.
- **Los casos de uso no escriben eventos.** El servicio solo cambia el aggregate y llama a `SaveChangesAsync`; el DbContext recoge los eventos pendientes. Así es imposible olvidar registrar un evento en un caso de uso nuevo.
- **Inmutable.** No hay ruta para editar ni borrar eventos. Un historial que se puede reescribir no sirve como registro.
- **404 si el cliente no es tuyo.** Los eventos ya tienen el filtro por cuenta, así que un cliente ajeno daría una lista vacía. Compruebo primero que el cliente exista para responder 404, igual que el resto de rutas de clientes.
- **Un cambio sin efecto no deja evento.** Enviar el mismo nombre otra vez no registra nada; el historial cuenta hechos, no peticiones.
