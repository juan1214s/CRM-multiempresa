# Webhooks

Un webhook avisa a otro sistema (por ejemplo, la tienda) cuando algo pasa en el CRM. Las entregas se crean en la misma transacción que el evento, se firman con HMAC, se envían por HTTPS con bloqueo de destinos internos y se reintentan con espera creciente. El despachador está **apagado por defecto** (`Webhooks:DispatcherEnabled`): encendido, envía de verdad a las URLs de las suscripciones.

Todas las rutas exigen la **sesión de un admin** (cookie `crm_session`, ver [usuarios y sesión](usuarios-y-sesion.md)). Con una API key, aunque sea la de la tienda, o con la sesión de un `member` responden 403. Los errores tienen el cuerpo `{ "title": "...", "status": 400, "traceId": "..." }`. La sesión tiene un límite de peticiones por minuto: al superarlo responde 429 con `Retry-After` (ver [límite de peticiones](../arquitectura.md#límite-de-peticiones)).

## Cómo funciona

1. Un caso de uso cambia algo (por ejemplo, crea un cliente) y llama a `SaveChangesAsync`.
2. El DbContext guarda el cambio, crea la fila en `events` y, por cada suscripción **activa** de **la misma empresa** cuyo `eventTypes` contiene ese tipo (o `*`), crea una fila en `webhook_deliveries` en estado `pending`. Todo en una sola transacción.
3. **Reclamar** (`WebhookClaimer`): cada `PollIntervalSeconds`, el worker reserva hasta `BatchSize` entregas pendientes y vencidas de suscripciones activas. La reserva (`locked_until`) dura `LeaseSeconds` y se pone en una sola sentencia con `FOR UPDATE SKIP LOCKED`: dos procesos a la vez nunca reciben la misma entrega.
4. Los ids reservados pasan a una cola (`IWebhookQueue`). Hoy es una cola en memoria que los entrega en el mismo proceso, hasta `MaxParallelDeliveries` a la vez.
5. **Entregar** (`WebhookDeliverer`): por cada id, comprueba que la entrega todavía toque (sigue `pending` y su `nextRetryAt` ya pasó), arma el cuerpo, lo firma y lo envía con `HttpWebhookSender`.
6. Si el envío falla, programa un reintento: 1 min, 5 min, 30 min, 2 h y 12 h. Al sexto fallo la entrega queda `failed`. Marcar el resultado libera la reserva; si el proceso muere antes, la reserva vence y otro proceso retoma la entrega.

Reclamar y entregar están separados para que el mismo código sirva con otra cola: por ejemplo, una Lambda que reclama y publica en SQS, y otra que entrega cada mensaje.

Cuerpo que recibiría el receptor:

```json
{
  "id": 15,
  "type": "customer.created",
  "accountId": 12,
  "createdAt": "2026-12-02T01:27:14.766807+00:00",
  "data": { "email": "webhook@correo.com", "firstName": null, "lastName": null }
}
```

Encabezado de firma:

```
X-Webhook-Signature: t=1764638834,v1=5d41402abc4b2a76b9719d911017c592...
```

`v1` es HMAC-SHA256 en hexadecimal sobre el texto `"{t}.{cuerpo}"`, usando el secreto de la suscripción. Para verificarlo, el receptor recalcula la firma con su secreto, la compara en tiempo constante y rechaza un `t` de hace más de unos minutos. Cada intento se firma con su propia hora, así que un reintento lleva un `t` nuevo.

### Cómo se envía

| Qué | Cómo |
|---|---|
| Petición | `POST` a la URL de la suscripción con `Content-Type: application/json`, `X-Webhook-Signature`, `X-Webhook-Id` (el `id` del evento) y `User-Agent: Crm-Webhooks/1.0`. |
| Éxito | Solo un código 2xx. |
| Redirecciones | No se siguen: un 3xx cuenta como fallo. El receptor debe registrar su URL definitiva. |
| Tiempo límite | `TimeoutSeconds` (10 por defecto) para todo el intento, incluida la lectura de la respuesta. Vencido, es un fallo y se reintenta. |
| Respuesta guardada | Se leen como mucho 4 KB y se guardan los primeros 500 caracteres en `responseBody`. |
| Destinos bloqueados | Solo `https`. El DNS se resuelve al conectar y se rechaza el host si alguna de sus IPs es loopback, de red privada, link-local (como la metadata de la nube, `169.254.169.254`), CGNAT, multicast o reservada, también en IPv6. Se conecta a esas mismas IPs. Un destino bloqueado cuenta como intento fallido, deja `Destino bloqueado: ...` en `responseBody` y escribe el evento de seguridad 4004. Este bloqueo no se puede apagar por configuración. |

**El receptor puede recibir un aviso más de una vez.** Pasa si responde después del tiempo límite, o si el proceso se cae después de enviar y antes de guardar el resultado. El `id` del cuerpo (y `X-Webhook-Id`) es el del evento y no cambia entre reintentos: el receptor debe guardarlo y descartar un aviso que ya procesó.

Para probarlo a mano, enciende el despachador al arrancar la API (`Webhooks__DispatcherEnabled=true`) y usa como receptor una URL HTTPS pública: un servicio de prueba de webhooks, con datos inventados, o un túnel hacia un receptor local. `localhost` está bloqueado a propósito.

Configuración en `appsettings.json`:

| Clave | Por defecto | Qué hace |
|---|---|---|
| `Webhooks:DispatcherEnabled` | `false` | Si es `false`, el proceso en segundo plano ni siquiera se registra. Encendido, envía de verdad. |
| `Webhooks:PollIntervalSeconds` | `30` | Cada cuánto reclama entregas vencidas. |
| `Webhooks:BatchSize` | `50` | Cuántas entregas reclama por vuelta. |
| `Webhooks:TimeoutSeconds` | `10` | Tiempo límite de cada intento. |
| `Webhooks:MaxParallelDeliveries` | `4` | Cuántas entregas se envían a la vez en un proceso. Cada una usa una conexión a la base mientras dura. |
| `Webhooks:LeaseSeconds` | `300` | Cuánto dura la reserva de una entrega reclamada. Debe superar el peor lote: `BatchSize / MaxParallelDeliveries * TimeoutSeconds` (125 s con los valores por defecto). |

---

## POST /api/webhooks/subscriptions

### Para qué sirve
Crea una suscripción: a qué URL avisar y de qué tipos de evento.

### Autenticación
Sesión de un admin. Con API key o como `member`: 403.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `url` | string | sí | URL absoluta con `https`. Máximo 2000 caracteres. |
| `eventTypes` | arreglo de string | sí | Al menos uno. Cada uno con el formato `área.acción` (por ejemplo `order.created`) o `*` para todos. Se guardan en minúsculas y sin repetir. |

### Respuesta de éxito: 201 Created

```json
{
  "id": 1,
  "url": "https://tienda.ejemplo.com/hooks",
  "eventTypes": ["customer.created", "order.created"],
  "secret": "whsec_dJfv3kR9...",
  "createdAt": "2026-12-02T01:27:14.370667+00:00"
}
```

### Errores

| Código | Cuándo |
|---|---|
| 400 | URL vacía, relativa, sin `https` o demasiado larga; `eventTypes` vacío o con un tipo mal formado; JSON mal formado. |
| 401 | Sin sesión ni API key, o la sesión venció. |
| 403 | Llamada con API key (de cualquier tipo), o el usuario es `member`. |

### Eventos que levanta
Ninguno. Desde este momento, los eventos de la empresa que coincidan crean entregas pendientes.

### Ejemplo

```bash
curl -s -X POST http://localhost:5207/api/webhooks/subscriptions \
  -b cookies.txt -H "Content-Type: application/json" \
  -d '{"url": "https://tienda.ejemplo.com/hooks", "eventTypes": ["customer.created", "order.created"]}'
```

### Por qué es así
- **El secreto se muestra una sola vez.** Igual que la API key, si queda en un listado acaba en capturas de pantalla y logs. A diferencia de la API key, aquí sí lo guardo en claro, porque para firmar cada envío necesito leerlo; no se puede firmar con un hash.
- **`whsec_` más 32 bytes aleatorios.** 256 bits de azar hacen imposible adivinarlo, y el prefijo permite reconocerlo de un vistazo, por ejemplo si se filtra en un repositorio.
- **Solo `https` desde ya.** El cuerpo lleva datos de clientes. Aunque hoy no se envía nada, es más fácil rechazar `http` ahora que migrar suscripciones inseguras cuando exista el envío real.
- **Validación del formato del tipo.** Un error de tipeo (`customer.creatd`) crearía una suscripción que nunca recibe nada, sin que nadie lo note. Exijo al menos el formato `área.acción`.

---

## GET /api/webhooks/subscriptions

### Para qué sirve
Lista las suscripciones de la empresa, sin secretos.

### Autenticación
Sesión de un admin. Con API key o como `member`: 403.

### Petición
No tiene cuerpo ni parámetros.

### Respuesta de éxito: 200 OK

```json
[
  { "id": 1, "url": "https://tienda.ejemplo.com/hooks", "eventTypes": ["customer.created", "order.created"], "active": true, "createdAt": "2026-12-02T01:27:14.370667+00:00" }
]
```

### Errores

| Código | Cuándo |
|---|---|
| 401 | Sin sesión ni API key, o la sesión venció. |
| 403 | Llamada con API key (de cualquier tipo), o el usuario es `member`. |

### Eventos que levanta
Ninguno.

### Ejemplo

```bash
curl -s http://localhost:5207/api/webhooks/subscriptions -b cookies.txt
```

### Por qué es así
- **El DTO del listado no tiene campo `secret`.** No es que lo oculte al serializar: el tipo de respuesta simplemente no lo tiene, así que no hay forma de que se cuele por un cambio descuidado.
- **Incluye las desactivadas.** Así se ve qué suscripciones existieron y por qué hay entregas que apuntan a ellas.

---

## DELETE /api/webhooks/subscriptions/{id}

### Para qué sirve
Desactiva una suscripción.

### Autenticación
Sesión de un admin. Con API key o como `member`: 403.

### Petición
`id` en la URL. No tiene cuerpo.

### Respuesta de éxito: 204 No Content
Sin cuerpo.

### Errores

| Código | Cuándo |
|---|---|
| 401 | Sin sesión ni API key, o la sesión venció. |
| 403 | Llamada con API key (de cualquier tipo), o el usuario es `member`. |
| 404 | La suscripción no existe o pertenece a otra empresa. |

### Eventos que levanta
Ninguno.

### Ejemplo

```bash
curl -i -X DELETE http://localhost:5207/api/webhooks/subscriptions/1 -b cookies.txt
```

### Por qué es así
- **Desactivar y no borrar.** Las entregas registradas apuntan a la suscripción; borrarla se las llevaría en cascada y perdería el registro de a quién se intentó avisar.
- **El despachador ignora sus pendientes.** No solo deja de recibir entregas nuevas: las que ya estaban en cola tampoco se envían. Si alguien desactiva una suscripción es porque no quiere más avisos.

---

## GET /api/webhooks/deliveries

### Para qué sirve
Lista las entregas de la empresa, las más nuevas primero. Sirve para ver qué se intentó avisar y qué respondió el receptor.

### Autenticación
Sesión de un admin. Con API key o como `member`: 403.

### Petición

| Parámetro | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `status` | string | no | `pending`, `delivered` o `failed`. |
| `take` | entero | no | Por defecto 50, máximo 200. |

### Respuesta de éxito: 200 OK

```json
[
  {
    "id": 1, "eventId": 15, "eventType": "customer.created", "subscriptionId": 1,
    "status": "pending", "attempt": 0, "responseCode": null, "responseBody": null,
    "attemptedAt": null, "nextRetryAt": "2026-12-02T01:27:14.766807+00:00",
    "createdAt": "2026-12-02T01:27:14.766807+00:00"
  }
]
```

### Errores

| Código | Cuándo |
|---|---|
| 400 | `status` desconocido, o `take` no es un número. |
| 401 | Sin sesión ni API key, o la sesión venció. |
| 403 | Llamada con API key (de cualquier tipo), o el usuario es `member`. |

### Eventos que levanta
Ninguno.

### Ejemplo

```bash
curl -s "http://localhost:5207/api/webhooks/deliveries?status=pending&take=20" -b cookies.txt
```

### Por qué es así
- **`take` y no paginación.** Es una vista de diagnóstico ("¿qué pasó con los últimos avisos?"), no un listado para recorrer entero.
- **Aislada aunque la tabla no tenga `account_id`.** Las entregas se filtran a través de su suscripción con un filtro global, igual que el resto de tablas, y hay una prueba que lo comprueba directamente sobre el DbContext.

---

## Decisiones del diseño

- **Solo un admin con sesión.** Una suscripción decide a qué URL salen los datos de los clientes: suscribir una URL propia a `*` es una forma de llevarse cada cliente nuevo. Antes cualquier sesión y cualquier API key de lectura y escritura podían hacerlo, así que bastaba un `member` o una key de la tienda filtrada. Ahora estas rutas se tratan como Equipo y API keys: el permiso está en el grupo (`RequireAdmin()`), así una ruta nueva de webhooks queda protegida sin acordarse. Listar suscripciones y entregas también es solo de admin, porque muestran las URLs de los receptores y lo que respondieron.
- **Outbox.** El evento y sus entregas se guardan en la misma transacción que el cambio. Nunca se avisa de algo que no se guardó, y nunca se guarda algo sin su aviso pendiente.
- **La cuenta sale del evento, no de la petición.** Al crear entregas busco suscripciones con `IgnoreQueryFilters()` y un `WHERE account_id IN (...)` con las cuentas de los eventos. Un evento de la empresa A no puede encolar un aviso a la suscripción de la empresa B.
- **Reclamar y entregar son procesos del sistema.** No actúan en nombre de ninguna empresa: reclamar ve las entregas de todas, y entregar toma la cuenta de la entrega (su evento y su suscripción), nunca de una petición.
- **El `id` del cuerpo es el del evento.** Si el receptor recibe el mismo aviso dos veces (un reintento tras un timeout), puede reconocerlo y descartarlo.
- **Reserva antes de enviar.** Sin ella, dos procesos (dos instancias de la API, o un reinicio a mitad de un lote) tomarían las mismas entregas y avisarían dos veces. La reserva vence sola, así que un proceso que muere no deja entregas atascadas.
- **Bloqueo de SSRF al conectar.** Sin él, una suscripción a `https://169.254.169.254/...` haría que el CRM pidiera credenciales a la metadata de la nube y guardara la respuesta. Se valida la IP en el momento de conectar y se conecta a esa misma IP, para que un DNS que cambia entre validar y conectar no se lo salte (ver [decisiones](../decisiones.md#bloqueo-de-ssrf-al-conectar-no-antes-de-enviar)).
- **Apagado por defecto.** Encendido, envía de verdad a las URLs de las suscripciones que haya en la base; en desarrollo eso puede ser una URL real de alguien. Se enciende a propósito.
