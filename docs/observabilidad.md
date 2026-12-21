# Observabilidad

Cómo saber qué pasa con la API en producción: qué se registra, cómo seguir una petición de punta a punta, qué métricas hay, qué alarmas conviene poner y cómo verlo todo en local.

Resumen:

| Señal | Dónde sale | Para qué |
|---|---|---|
| **Logs** | Consola en JSON (una línea por evento). Además, por OTLP si se configura. | Qué pasó, a qué empresa, desde qué IP. Seguridad y auditoría. |
| **Trazas** | OTLP (OpenTelemetry), solo si se configura. | Por qué una petición fue lenta: cada consulta SQL con su duración. |
| **Métricas** | OTLP (OpenTelemetry), solo si se configura. | Latencia, tasa de errores, logins fallidos, webhooks agotados. Sobre esto van las alarmas. |
| **Health checks** | `GET /health/live` y `GET /health/ready`. | Que el balanceador y el orquestador sepan si la instancia vive y si puede atender. |

Todo se une por el **traceId**: el mismo id de 32 caracteres está en el encabezado `X-Trace-Id` de cada respuesta, en el campo `traceId` de cada error, en cada log de la petición y en su traza.

---

## Seguir una petición: el traceId

Toda respuesta lleva el encabezado `X-Trace-Id` y todo error lo repite en el cuerpo:

```json
{ "title": "El cliente no existe.", "status": 404, "traceId": "4bf92f3577b34da6a3ce929d0e0e4736" }
```

Si el dashboard o una integración reportan un error, con ese id se encuentran todos los logs de la petición (CloudWatch Logs Insights: `filter @message like /4bf92f3577b34da6a3ce929d0e0e4736/`) y su traza en X-Ray o en el Aspire Dashboard. El dashboard debería mostrarlo en sus mensajes de error ("Código de soporte: 4bf92f…").

El id lo crea ASP.NET Core al recibir la petición (W3C Trace Context). Si la petición ya trae un encabezado `traceparent` (otro servicio que propaga su traza), se continúa esa traza.

---

## Logs

### Formato

En producción (`appsettings.json`) cada log es una línea JSON con el formateador de consola de .NET, sin Serilog ni otra librería: el contenedor escribe a stdout y CloudWatch (o cualquier recolector) lo lee de ahí. En Desarrollo (`appsettings.Development.json`) sale en texto simple, una línea por log.

Un log por petición, tal como sale (formateado aquí para leerlo):

```json
{
  "Timestamp": "2026-12-08T19:21:38.315Z",
  "EventId": 1000,
  "LogLevel": "Warning",
  "Category": "Crm.Api.RequestLoggingMiddleware",
  "Message": "GET /api/me respondió 401 en 29.5 ms (cuenta -, -, ip 203.0.113.9, traza da912aa4741f0d3d401d744c33ef3356)",
  "State": {
    "Method": "GET", "Route": "/api/me", "Path": "/api/me", "StatusCode": 401, "ElapsedMs": 29.5,
    "AccountId": null, "UserId": null, "ApiKeyId": null, "AuthKind": null,
    "ClientIp": "203.0.113.9", "UserAgent": "curl/8.5.0", "TraceId": "da912aa4741f0d3d401d744c33ef3356",
    "{OriginalFormat}": "{Method} {Route} respondió {StatusCode} en {ElapsedMs} ms (...)"
  },
  "Scopes": [ { "TraceId": "da912aa4…", "SpanId": "63d4b100…" }, { "RequestPath": "/api/me", "RequestId": "0HNQ…" } ]
}
```

Los datos importantes están en **`State`**, con nombre fijo (`State.AccountId`, `State.StatusCode`…), y no solo en `Scopes`: en `Scopes` la posición de cada dato dentro del arreglo cambia según qué middleware abrió el scope, así que no se puede filtrar por él de forma fiable.

### El log por petición (EventId 1000)

`RequestLoggingMiddleware` escribe un log al terminar cada petición, incluidas las que terminan en 500 (va por fuera del manejador de excepciones).

| Campo | Ejemplo | Nota |
|---|---|---|
| `Method` | `GET` | |
| `Route` | `/api/customers/{id:long}` | La plantilla del endpoint: agrupa todas las peticiones de una ruta. `(sin ruta)` si no hubo endpoint (404 de una URL inexistente). |
| `Path` | `/api/customers/42` | La ruta real, sin query string (puede llevar datos de búsqueda de clientes). |
| `StatusCode` | `200` | |
| `ElapsedMs` | `12.3` | Desde que entró hasta que salió, con un decimal. |
| `AccountId` | `7` | Null si la petición no se autenticó. |
| `UserId` | `3` | Solo con sesión. |
| `ApiKeyId` | `4` | Solo con API key: qué key fue, para revocar la correcta si se filtró. |
| `AuthKind` | `apikey` / `session` | Null si no se autenticó. |
| `ClientIp` | `203.0.113.9` | La IP real del cliente (ver [IP del cliente](#ip-del-cliente)). |
| `UserAgent` | `curl/8.5.0` | Recortado a 200 caracteres. |
| `TraceId` | `da912aa4…` | El mismo de `X-Trace-Id`. |

Nivel: **Information** para 2xx, 3xx y la mayoría de 4xx; **Warning** para 401, 403 y 429 (en volumen indican alguien probando credenciales o una integración rota); **Error** para 5xx.

`/health`, `/health/live` y `/health/ready` no se registran: un balanceador los consulta cada pocos segundos.

### Catálogo de eventos

Los `EventId` son estables: las alarmas y las consultas filtran por número, no por el texto del mensaje, que puede cambiar. Los de la capa Api están en `src/Crm.Api/Observability/ApiLog.cs` y los de Application en `src/Crm.Application/Common/AppLog.cs`.

| EventId | Nombre | Nivel | Campos en `State` | Cuándo |
|---|---|---|---|---|
| 1000 | RequestCompleted | Info / Warning / Error | Ver tabla anterior | Cada petición, salvo `/health*`. |
| 1001 | UnhandledException | Error | Method, Route, AccountId, UserId, TraceId + excepción | Un error no controlado (500). El cliente solo recibe "Ocurrió un error inesperado." |
| 2000 | AuthRejected | Warning | Method, Path, Reason, ClientIp | Petición a `/api` rechazada. Reason: `missing_credentials`, `invalid_api_key`, `invalid_session`. |
| 2001 | ReadOnlyKeyRejected | Warning | ApiKeyId, Method, Path, AccountId, ClientIp | Una key de solo lectura intentó escribir. |
| 2002 | AdminKeyRejected | Warning | Path, ClientIp | `X-Admin-Key` ausente o incorrecta en el alta de empresas. |
| 2003 | AdminKeyNotConfigured | Warning | ClientIp | Alta de empresas con `Admin:Key` vacía (503). |
| 2004 | RateLimited | Warning | Limit, Method, Path, AccountId, ApiKeyId, UserId, ClientIp | Se superó un límite de peticiones (429). Limit: `apikey`, `session` o `anonymous_ip`. Sin la key: con `ApiKeyId` se sabe a quién avisar o qué key revocar. |
| 2100 | LoginSucceeded | Information | Email, UserId, AccountId, ClientIp | Login correcto. |
| 2101 | LoginFailed | Warning | Email, Reason, ClientIp | Login fallido. Reason: `unknown_email`, `wrong_password`, `inactive`, `invitation_pending`. El cliente recibe siempre el mismo 401. |
| 2102 | LoginLocked | Warning | Email, LockedUntil, ClientIp | El email está bloqueado por intentos (429). |
| 2103 | InvitationAccepted | Information | Email, UserId, AccountId, ClientIp | Alguien aceptó su invitación. |
| 2104 | InvitationRejected | Warning | ClientIp | Token de invitación inválido o vencido. |
| 2105 | PasswordChanged | Information | Email, UserId, AccountId | Cambio de contraseña. |
| 2106 | PasswordChangeRejected | Warning | Email, UserId, AccountId | La contraseña actual no coincidía. |
| 3000 | AccountCreated | Information | AccountId, AccountName, OwnerEmail | Alta de empresa. |
| 3001 | ApiKeyCreated | Information | ApiKeyId, ApiKeyName, ApiKeyPrefix, ReadOnly, ActorUserId, AccountId | |
| 3002 | ApiKeyRevoked | Information | ApiKeyId, ApiKeyName, ApiKeyPrefix, ActorUserId, AccountId | |
| 3003 | UserInvited | Information | Email, Role, TargetUserId, ActorUserId, AccountId | |
| 3004 | UserUpdated | Information | TargetUserId, Email, OldRole, OldActive, Role, Active, ActorUserId, AccountId | Cambio de rol o de acceso, con el antes y el después. |
| 3005 | InvitationReissued | Information | Email, TargetUserId, ActorUserId, AccountId | |
| 3006 | WebhookSubscriptionCreated | Information | SubscriptionId, TargetHost, EventTypes, ActorUserId, AccountId | Solo el host del destino. |
| 3007 | WebhookSubscriptionDeactivated | Information | SubscriptionId, TargetHost, ActorUserId, AccountId | |
| 4000 | WebhookDelivered | Information | DeliveryId, EventType, TargetHost, ResponseCode, Attempt, AccountId | |
| 4001 | WebhookFailed | Warning | … + NextRetryAt | Falló y se reintentará. |
| 4002 | WebhookExhausted | Error | DeliveryId, EventType, TargetHost, ResponseCode, Attempt, AccountId | Agotó sus 6 intentos: nadie lo volverá a intentar. |
| 4003 | WebhookSenderError | Warning | DeliveryId, EventType, TargetHost, Attempt, AccountId + excepción | El envío lanzó una excepción (timeout, DNS…). |
| 4004 | WebhookDestinationBlocked | Warning | DeliveryId, TargetHost, Reason, EventType, Attempt, AccountId | Seguridad: la URL apunta a la red interna o a la metadata de la nube (SSRF). No se conectó. |
| 4005 | WebhookDeliverySkipped | Information | DeliveryId, Reason | Un aviso repetido o una entrega que ya no toca, descartado sin enviar. Muchos seguidos indican una reserva demasiado corta. |

Los rangos: **1xxx** peticiones, **2xxx** seguridad, **3xxx** auditoría (quién cambió accesos o configuración), **4xxx** webhooks. Además, todo log escrito durante una petición autenticada lleva en `Scopes` el `AccountId`, `UserId` y `ApiKeyId` (lo abre `ApiKeyMiddleware`), así que un warning de EF Core o un error de un servicio también dicen de qué empresa era.

### Qué se registra y qué nunca

**Sí:** el email de quien entra o falla al entrar, la IP del cliente, el user agent, la empresa, el usuario y la key de cada petición, la ruta, y en auditoría el antes y el después de cada cambio de accesos.

**Nunca:** contraseñas, API keys (ni la que falla: solo su id cuando es válida), tokens de invitación, secretos de webhook, `X-Admin-Key`, cookies, cuerpos de petición o respuesta, query strings, el cuerpo de un webhook (lleva datos de clientes) ni la URL completa de un webhook (puede llevar un token; solo el host). Hay pruebas que lo comprueban (`LoggingTests`, `SecurityLogTests`, `WebhookDispatcherTests`).

El email y la IP son datos personales. Se registran a propósito porque sin ellos no se puede investigar un ataque ni atender a un usuario ("no puedo entrar"). A cambio, los logs deben tener una **retención limitada** (ver [CloudWatch](#en-aws-con-cloudwatch)) y acceso restringido.

---

## IP del cliente

La IP sale de `HttpContext.Connection.RemoteIpAddress`. Detrás de un balanceador, esa es la IP del balanceador; la real viene en `X-Forwarded-For`. `UseForwardedHeaders` la reemplaza, pero **solo si la petición llega desde un proxy de confianza**: si cualquiera pudiera mandar `X-Forwarded-For`, un atacante elegiría la IP que queda en los logs y en la base.

| Clave | Valor | Ejemplo |
|---|---|---|
| `ForwardedHeaders:KnownProxies` | IPs exactas de los proxies de confianza. | `["10.0.1.15"]` |
| `ForwardedHeaders:KnownNetworks` | Redes en CIDR. En AWS, la VPC o las subredes del balanceador. | `["10.0.0.0/16"]` |

Sin configurar, solo se confía en el loopback (`127.0.0.1`, `::1`): sirve para un proxy en la misma máquina. Solo se toma el último salto (`ForwardLimit = 1`): el que agregó nuestro balanceador; los anteriores los escribe el cliente. Las IPv4 que llegan como IPv6 mapeadas (`::ffff:1.2.3.4`) se guardan como IPv4.

Además de los logs, la IP queda en la base:

| Columna | Se actualiza | Sale en |
|---|---|---|
| `users.last_login_ip` (`inet`) | En cada login correcto y al aceptar una invitación. | `GET /api/users` → `lastLoginIp` |
| `api_keys.last_used_ip` (`inet`) | En cada petición con esa key. | `GET /api/api-keys` → `lastUsedIp` |

No hay IP en `customers`: los clientes de cada empresa nunca llaman a la API (lo hace la tienda con su key), así que ahí quedaría la IP del servidor de la tienda. El historial completo de IPs está en los logs.

---

## Métricas

Se exportan por OTLP cuando OpenTelemetry está activo (ver [Activarlo](#activar-opentelemetry)).

| Origen | Métricas principales |
|---|---|
| ASP.NET Core | `http.server.request.duration` (histograma, por `http.route`, `http.request.method` y `http.response.status_code`): latencia y tasa de errores por ruta. `http.server.active_requests`, conexiones de Kestrel. |
| HttpClient | `http.client.request.duration`: duración y códigos de los envíos de webhooks (`HttpWebhookSender`). |
| Npgsql | Conexiones del pool (usadas, libres, esperando) y duración de comandos. |
| System.Runtime | GC, memoria, hilos del pool, excepciones. |
| `Crm` (propias, `CrmMetrics`) | `crm.auth.logins{result=success\|failed\|locked}`, `crm.auth.rejections{reason=missing_credentials\|invalid_api_key\|invalid_session\|read_only_key\|admin_key}`, `crm.webhooks.deliveries{result=delivered\|retrying\|exhausted}`, `crm.ratelimit.rejections{limit=apikey\|session\|anonymous_ip}`. |

Las etiquetas de las métricas propias son de un conjunto pequeño y fijo. **Nunca** `AccountId`, email ni IP: cada valor distinto crea una serie nueva, y con cientos de empresas el costo (en CloudWatch se paga por métrica) crecería sin control. El detalle por empresa está en los logs y en las trazas.

---

## Trazas

Con OpenTelemetry activo, cada petición es una traza con:

- el span del servidor (ruta, método, código), con `crm.account_id` y `crm.auth_kind` que agrega `ApiKeyMiddleware` en cuanto sabe quién llama;
- un span hijo por cada consulta a Postgres (Npgsql publica sus propias trazas): el SQL con parámetros, **sin sus valores**;
- spans de HttpClient cuando haya llamadas salientes.

Los health checks no generan trazas. El muestreo se controla con `Observability:TraceSampleRatio` (de 0 a 1; 1 por defecto). Con mucho tráfico conviene bajarlo (`0.1` guarda una de cada diez). Una traza que ya viene muestreada desde otro servicio se respeta siempre.

---

## Health checks

| Ruta | Revisa | Responde | Uso |
|---|---|---|---|
| `GET /health/live` | Nada: solo que el proceso responda. | `200 {"status":"ok"}` | Liveness del contenedor. Si falla, reiniciar. |
| `GET /health/ready` | Que Postgres responda, con un límite de 3 segundos. | `200 {"status":"ok","checks":{"postgres":"ok"}}` o `503 {"status":"unavailable","checks":{"postgres":"unavailable"}}` | Health check del target group del balanceador: deja de mandar tráfico a una instancia que no puede atenderlo. |
| `GET /health` | Igual que live. | `200 {"status":"ok"}` | Se conserva para no romper a quien ya lo usa. |

`live` no revisa la base a propósito: si Postgres cae, reiniciar la API no lo arregla y solo multiplicaría las conexiones al volver. Ninguna exige API key y ninguna revela detalles internos; el motivo de un fallo queda en el log.

---

## Activar OpenTelemetry

OpenTelemetry solo se activa si existe la variable `OTEL_EXPORTER_OTLP_ENDPOINT`. Sin ella no se registra nada (ni listeners ni exportadores), y los logs siguen saliendo por consola.

| Variable | Valor | Por defecto |
|---|---|---|
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Dónde está el collector. `http://localhost:4317` (gRPC). | Sin valor: OpenTelemetry apagado. |
| `OTEL_EXPORTER_OTLP_PROTOCOL` | `grpc` o `http/protobuf` (en ese caso, puerto 4318). | `grpc` |
| `OTEL_SERVICE_NAME` | Nombre del servicio en las trazas y métricas. | `crm-api` |
| `Observability:TraceSampleRatio` | Fracción de trazas que se guardan. | `1.0` |

### En local, con el Aspire Dashboard

`docker-compose.yml` trae el Aspire Dashboard en un perfil aparte, para que no arranque con el Postgres de siempre:

```bash
docker compose --profile observability up -d      # Postgres + panel
OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317 dotnet run --project src/Crm.Api --urls http://localhost:5207
```

En PowerShell: `$env:OTEL_EXPORTER_OTLP_ENDPOINT="http://localhost:4317"` antes del `dotnet run`.

El panel queda en http://localhost:18888, con los logs estructurados (filtrables por `AccountId`, `Email`, `ClientIp`…), las trazas con sus consultas SQL y las métricas. Solo escucha en `127.0.0.1` y no pide login: es solo para desarrollo. Las métricas se exportan cada 60 segundos, así que tardan un minuto en aparecer. Con la variable puesta, `dotnet run` también envía su propia telemetría (aparece como `dotnet-cli`): se puede ignorar.

### En AWS, con CloudWatch

Pensado para ECS (Fargate) detrás de un Application Load Balancer:

1. **Logs:** el contenedor escribe JSON a stdout y el driver `awslogs` (o FireLens) lo envía a un log group de CloudWatch Logs. CloudWatch detecta los campos JSON solo: `State.AccountId`, `State.StatusCode`, etc. Poner al log group una **retención** acorde a la política de datos (por ejemplo 30 o 90 días): los logs llevan emails e IPs.
2. **Trazas y métricas:** un sidecar con el **AWS Distro for OpenTelemetry (ADOT) Collector** recibe OTLP en `localhost:4317`, manda las trazas a **X-Ray** y las métricas a **CloudWatch** (formato EMF). En la tarea: `OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317`.
3. **IP real:** `ForwardedHeaders__KnownNetworks__0=10.0.0.0/16` (el CIDR de la VPC o de las subredes del ALB).
4. **Health checks:** target group del ALB → `/health/ready`; health check del contenedor → `/health/live`.

---

## Consultas de CloudWatch Logs Insights

`EventId` es un número en la raíz del JSON y los campos de cada evento están en `State`.

**Latencia por ruta (p95):**

```
filter EventId = 1000
| stats count(*) as peticiones, pct(State.ElapsedMs, 95) as p95_ms, avg(State.ElapsedMs) as promedio_ms by State.Route
| sort p95_ms desc
```

**Errores 5xx por ruta, cada 5 minutos:**

```
filter EventId = 1000 and State.StatusCode >= 500
| stats count(*) as errores by State.Route, bin(5m)
```

**Todo lo de una petición (con el traceId que dio el cliente):**

```
filter @message like /4bf92f3577b34da6a3ce929d0e0e4736/
| sort @timestamp asc
```

**Warnings y errores de una empresa:**

```
filter @message like /"AccountId":42[,}]/ and LogLevel in ["Warning", "Error", "Critical"]
| fields @timestamp, EventId, Message
| sort @timestamp desc
```

Se busca en el texto y no en `State.AccountId` para incluir también los logs que solo llevan la cuenta en `Scopes` (un warning de EF Core, por ejemplo).

**IPs con más logins fallidos (fuerza bruta):**

```
filter EventId = 2101
| stats count(*) as fallos, count_distinct(State.Email) as emails by State.ClientIp
| sort fallos desc
| limit 20
```

Muchos emails distintos desde una IP es alguien probando cuentas; muchos fallos de un solo email desde varias IPs es alguien atacando esa cuenta.

**Historial de acceso de una persona:**

```
filter State.Email = "ana@tienda.com" and EventId >= 2100 and EventId < 2200
| fields @timestamp, EventId, State.Reason, State.ClientIp
| sort @timestamp desc
```

**Auditoría de una empresa (quién cambió accesos):**

```
filter EventId >= 3000 and EventId < 4000 and State.AccountId = 42
| fields @timestamp, State.ActorUserId, Message
| sort @timestamp desc
```

**Uso de una API key y desde dónde:**

```
filter EventId = 1000 and State.ApiKeyId = 4
| stats count(*) as peticiones, earliest(@timestamp) as primera, latest(@timestamp) as ultima by State.ClientIp
```

**Webhooks que agotaron sus intentos:**

```
filter EventId = 4002
| fields @timestamp, State.AccountId, State.TargetHost, State.EventType, State.ResponseCode
```

---

## Alarmas recomendadas

Se pueden crear de dos formas: sobre las métricas de OpenTelemetry (si el ADOT Collector está desplegado) o con **metric filters** sobre el log group, que no necesitan OpenTelemetry. El filtro de la última columna es el de un metric filter de CloudWatch Logs.

| Alarma | Condición sugerida | Metric filter sobre los logs |
|---|---|---|
| Errores del servidor | Más del 1 % de 5xx en 5 minutos, o 10 en total. | `{ ($.EventId = 1000) && ($.State.StatusCode >= 500) }` |
| Errores no controlados | 1 o más en 5 minutos. | `{ $.EventId = 1001 }` |
| Latencia | p95 de `http.server.request.duration` > 1 s durante 10 minutos. | (métrica de OpenTelemetry) |
| Instancia no lista | `UnHealthyHostCount` del target group > 0 durante 2 minutos. | (métrica del ALB) |
| Fuerza bruta en login | Más de 50 logins fallidos en 5 minutos. | `{ $.EventId = 2101 }` |
| Cuentas bloqueadas | Más de 10 bloqueos en 5 minutos. | `{ $.EventId = 2102 }` |
| Keys inválidas | Más de 100 rechazos `invalid_api_key` en 5 minutos (una integración con una key revocada, o alguien probando keys). | `{ ($.EventId = 2000) && ($.State.Reason = "invalid_api_key") }` |
| Clave de administración | 1 o más intentos fallidos: nadie debería probarla. | `{ $.EventId = 2002 }` |
| Webhooks perdidos | 1 o más entregas agotadas. | `{ $.EventId = 4002 }` |
| Destino de webhook bloqueado | 1 o más: alguien suscribió una URL hacia la red interna. | `{ $.EventId = 4004 }` |
| Despachador caído | Las Lambdas de reclamo o entrega (o la cola en memoria) registraron un error. | `{ (($.Category = "Crm.Lambda.WebhookClaim.Function") \|\| ($.Category = "Crm.Lambda.WebhookDeliver.Function") \|\| ($.Category = "Crm.Infrastructure.InProcessWebhookQueue")) && ($.LogLevel = "Error") }` |

Los umbrales son un punto de partida: conviene ajustarlos tras unas semanas viendo el tráfico normal.
