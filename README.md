# CRM multiempresa

API de un CRM para varias empresas, hecha en .NET 10 y PostgreSQL. Las personas de cada empresa entran con email y contraseña, sus integraciones usan API keys, y cada una solo ve sus propios datos: clientes con contacto, direcciones y tracking de campañas; su seguimiento (notas, etiquetas, tareas); un historial de todo lo que les pasa; y las compras que una tienda en línea registra por API.

Es un proyecto de portafolio: además de funcionar, cada decisión está explicada en el código (comentarios que dicen el porqué), en la documentación de cada ruta y en [`docs/decisiones.md`](docs/decisiones.md).

## Qué tiene

- **Multiempresa de verdad.** La empresa se deduce de la API key o de la sesión, nunca de un parámetro. Un filtro global de EF Core aísla toda tabla con cuenta, y una prueba falla si se agrega una entidad nueva sin cubrirla.
- **Usuarios y API keys.** Login con contraseña (PBKDF2) y cookie de sesión HttpOnly, roles `admin` y `member`, invitaciones de un solo uso, bloqueo tras intentos fallidos y acceso que se quita al instante. Varias API keys por empresa, con nombre y opción de solo lectura, que solo un admin con sesión puede crear o revocar.
- **Clientes** con email único por empresa, direcciones, tracking en `jsonb` (con búsqueda por índice GIN), notas, etiquetas, bloqueo y borrado lógico. El listado filtra por texto, id, nombre, email, teléfono, etiqueta, estado, consentimiento, fecha de alta, modificación o última compra, y rango de gasto.
- **Línea de tiempo** inmutable: cada cambio guarda un evento en la misma transacción que el cambio.
- **Tareas** sobre clientes.
- **Órdenes** que envía la tienda: idempotentes por `externalId`, con validación de totales en `decimal`, máquina de estados, resumen de gasto por cliente calculado en la base y un listado con filtros por fecha de compra o de modificación, número de la tienda, id del pago, estados y datos del cliente.
- **Webhooks** con patrón *outbox*: suscripciones, entregas pendientes, firma HMAC-SHA256, reintentos con espera creciente y envío HTTPS con bloqueo de destinos internos (SSRF), sin redirecciones y con tiempo límite. Las entregas se reservan antes de enviarse, así que dos procesos no envían la misma. Solo un admin con sesión gestiona las suscripciones; con API key responden 403.
- **Observabilidad.** Logs JSON con un registro por petición (empresa, ruta, código, duración, IP), eventos de seguridad y auditoría con `EventId` fijos, y un `traceId` en cada respuesta que lleva al log y a la traza exactos. OpenTelemetry (trazas con cada consulta SQL y métricas) cuando se configura un collector, health checks `live`/`ready`, y la última IP de cada usuario y cada API key guardada en la base. Ver [`docs/observabilidad.md`](docs/observabilidad.md).
- **Swagger** con todas las rutas, sus respuestas posibles y el botón "Authorize".
- **528 pruebas**: unitarias e integración con Testcontainers.

## Stack

.NET 10 · ASP.NET Core minimal APIs · EF Core 10 con Npgsql · PostgreSQL 16 · xUnit · Testcontainers · Swagger UI.

Sin MediatR, AutoMapper ni FluentValidation: menos piezas que entender y explicar.

## Cómo correrlo

Necesitas el SDK de .NET 10 (o uno más nuevo) y Docker.

```bash
docker compose up -d          # Postgres 16 vacío en el puerto 5433
dotnet tool restore           # dotnet-ef, en la versión fija de dotnet-tools.json
dotnet ef database update --project src/Crm.Infrastructure --startup-project src/Crm.Infrastructure \
  --connection "Host=localhost;Port=5433;Database=crm;Username=crm;Password=crm"   # crea las 16 tablas
dotnet build
dotnet test                   # usa su propio Postgres con Testcontainers y le aplica las migraciones
dotnet run --project src/Crm.Api --urls http://localhost:5207
```

Si tu volumen de Docker se creó antes de las migraciones (con el antiguo `db/crm.sql`), las tablas ya existen sin el historial de EF y `database update` falla al intentar crearlas. Bórralo con `docker compose down -v` (pierdes los datos de prueba) y vuelve a empezar.

Swagger queda en http://localhost:5207/swagger (solo en Desarrollo). Para probar las rutas de `/api`, pulsa **Authorize** y pega la API key, o inicia sesión con `POST /auth/login`: la cookie queda en el navegador y Swagger la envía sola.

`GET /health/live` (y `GET /health`, que se conserva igual) responde `200 {"status":"ok"}` si el proceso está vivo, sin revisar la base. `GET /health/ready` además revisa Postgres y responde 503 si no contesta en 3 segundos: es el que debe usar el balanceador. Ninguna exige API key ni sesión.

Toda respuesta lleva el encabezado `X-Trace-Id`, y todo error lo repite en el cuerpo (`{ "title", "status", "traceId" }`): con él se encuentra la petición en los logs. También lleva `Cache-Control: no-store`, `X-Content-Type-Options: nosniff` y `Cross-Origin-Resource-Policy: same-origin`, y fuera de Desarrollo, por HTTPS, HSTS (ver [`docs/arquitectura.md`](docs/arquitectura.md#cabeceras-de-seguridad)). Para ver logs, trazas y métricas en local con el Aspire Dashboard, ver [`docs/observabilidad.md`](docs/observabilidad.md#en-local-con-el-aspire-dashboard).

### Configuración

#### Cómo se lee

Hay dos archivos JSON porque ASP.NET Core lee la configuración **por capas**: cada capa pisa las claves que repite de la anterior y hereda las demás.

| Orden | Fuente | Cuándo se usa |
|---|---|---|
| 1 | `appsettings.json` | Siempre. Es la base y lo que vale en producción. No lleva secretos: la cadena de conexión y `Admin:Key` están vacías a propósito. |
| 2 | `appsettings.{Entorno}.json` | Solo en ese entorno. `appsettings.Development.json` repite únicamente lo que cambia en local: logs en texto, el Postgres de `docker-compose.yml` y una `Admin:Key` de prueba. |
| 3 | `dotnet user-secrets` | Solo en Desarrollo, en tu máquina y fuera del repositorio. Sirve para apuntar a otra base local sin tocar archivos versionados. |
| 4 | Variables de entorno | Siempre, y pisan todo lo anterior. Es como se configura el servidor. |
| 5 | AWS Parameter Store / Secrets Manager | Solo si existen las claves `Aws:*` (`Aws:ParameterStorePrefix`, `Aws:DbSecretId`, `Aws:OriginVerifySecretId`, `Aws:AdminKeySecretId`). En local no se registran ni se hacen llamadas a AWS. |

El **entorno** lo da la variable `ASPNETCORE_ENVIRONMENT`. `Properties/launchSettings.json` la pone en `Development` al correr con `dotnet run` o desde Visual Studio. En el servidor no se define, así que vale `Production` y no se carga `appsettings.Development.json`.

En una variable de entorno, cada `:` de la clave se escribe `__` (doble guion bajo): `ConnectionStrings:Crm` es `ConnectionStrings__Crm` y `RateLimiting:ApiKey:PermitLimit` es `RateLimiting__ApiKey__PermitLimit`. Las listas llevan el índice: `ForwardedHeaders__KnownNetworks__0=10.0.0.0/16`.

Un cambio en `appsettings.json` se aplica sin reiniciar solo en `RateLimiting`, `Admin:Key` y los niveles de `Logging:LogLevel`. El resto, y cualquier cambio en una variable de entorno, pide reiniciar la API.

#### Claves

| Clave | Dónde | Valor por defecto |
|---|---|---|
| `ConnectionStrings:Crm` | `appsettings.Development.json` | El Postgres de `docker-compose.yml` (puerto 5433). Vacía en `appsettings.json`: en el servidor va en una variable de entorno o en AWS Secrets Manager, nunca en el repositorio. |
| `Admin:Key` | `appsettings.Development.json` | `dev-admin-key-solo-local`. Vacía en `appsettings.json`: fuera de Desarrollo el alta de empresas responde 503 hasta que se configure. |
| `OriginVerify:Secret` | `appsettings.json` | Vacía: apagada en local. Si tiene valor, exige una única cabecera `X-Origin-Verify` con ese secreto (comparación en tiempo constante) o responde 403. Impide saltarse CloudFront hacia API Gateway. |
| `AllowedHosts` | `appsettings.json` | `*`: responde a cualquier valor del encabezado `Host`. En el servidor conviene poner el dominio real (`api.tudominio.com`; varios, separados por `;`) para rechazar peticiones con un `Host` inventado. |
| `Logging:LogLevel:Default` | `appsettings.json` | `Information`. Nivel mínimo de los logs propios. |
| `Logging:LogLevel:Microsoft.AspNetCore` / `Microsoft.EntityFrameworkCore` | `appsettings.json` | `Warning`. Silencia el detalle interno del framework y no escribe cada consulta SQL. |
| `Logging:Console:FormatterName` | `appsettings.json` / `appsettings.Development.json` | `json` (una línea JSON por log, para CloudWatch); `simple` en Desarrollo. |
| `Logging:Console:FormatterOptions` | `appsettings.json` / `appsettings.Development.json` | En JSON: con scopes (empresa, usuario y key de la petición), hora UTC con milisegundos y una línea por log. En Desarrollo: sin scopes, solo la hora y una línea por log. Ver [`docs/observabilidad.md`](docs/observabilidad.md). |
| `ForwardedHeaders:ForwardLimit` | `appsettings.json` | `1`. Cantidad de proxies propios al final de `X-Forwarded-For` (mínimo 1). En AWS (CloudFront + API Gateway) vale `2`. |
| `ForwardedHeaders:TrustAllProxies` | `appsettings.json` | `false`. En AWS vale `true` porque las IPs de borde de CloudFront rotan (solo seguro junto a `OriginVerify:Secret`). |
| `ForwardedHeaders:KnownProxies` / `KnownNetworks` | `appsettings.json` | Vacías: con `TrustAllProxies=false`, solo se cree `X-Forwarded-For` y `X-Forwarded-Proto` si vienen del loopback o de las IPs/CIDR listados. |
| `Aws:ParameterStorePrefix` | Variable de entorno | Vacía. En versión económica apunta al prefijo en Parameter Store (ej. `/crm/eco`). |
| `Aws:DbSecretId` | Variable de entorno | Vacía. Nombre o ARN del secreto JSON de RDS en Secrets Manager; se traduce a `ConnectionStrings:Crm` con `SslMode=Require`. |
| `Aws:DbHostOverride` | Variable de entorno | Vacía. Reemplaza el `host` del secreto de RDS por el endpoint de RDS Proxy cuando está configurado. |
| `Aws:OriginVerifySecretId` | Variable de entorno | Vacía. Secreto en Secrets Manager (texto plano o JSON `{"secret": "..."}`) para `OriginVerify:Secret`. |
| `Aws:AdminKeySecretId` | Variable de entorno | Vacía. Secreto en Secrets Manager (texto plano o JSON `{"value": "..."}`) para `Admin:Key`. |
| `RateLimiting:ApiKey` / `Session` / `AnonymousIp` | `appsettings.json` | `PermitLimit` 600 / 300 / 10 por `WindowSeconds` 60. Peticiones por minuto por API key, por usuario con sesión y por IP en login, aceptar invitación y alta de empresas. Al superarlo, 429 con `Retry-After`. Ver [`docs/arquitectura.md`](docs/arquitectura.md#límite-de-peticiones). |
| `Hsts:MaxAgeDays` | `appsettings.json` | `1`. Días que el navegador usará solo HTTPS en el dominio. Se sube a `365` cuando el HTTPS del dominio ya probó ser estable; `0` hace que el navegador olvide la regla. No puede ser negativo. |
| `Hsts:IncludeSubDomains` | `appsettings.json` | `false`. Con `true`, la regla se extiende a los subdominios del dominio de la API: actívalo solo si todos tienen HTTPS. Ver [`docs/arquitectura.md`](docs/arquitectura.md#cabeceras-de-seguridad). |
| `Observability:TraceSampleRatio` | `appsettings.json` | `1.0`. Fracción de trazas que se guardan (de 0 a 1). |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Variable de entorno | Sin valor: OpenTelemetry apagado. Con `http://localhost:4317`, envía trazas, métricas y logs a ese collector. |
| `OTEL_SERVICE_NAME` | Variable de entorno | `crm-api`. |
| `Webhooks:BatchSize` | `appsettings.json` | `50`. Cuántas entregas reclama `Crm.Lambda.WebhookClaim` en cada ejecución. |
| `Webhooks:TimeoutSeconds` | `appsettings.json` | `10`. Tiempo límite de cada envío. |
| `Webhooks:SqsQueueUrl` | `appsettings.json` | Vacía. URL de la cola SQS donde `Crm.Lambda.WebhookClaim` publica los ids de entrega. Solo la necesita esa Lambda. |
| `Webhooks:LeaseSeconds` | `appsettings.json` | `300`. Duración de la reserva de una entrega; debe superar la espera en SQS más el tiempo de entrega (ver [webhooks](docs/api/webhooks.md)). |

Para usar otra base sin tocar archivos del repositorio:

```bash
dotnet user-secrets set "ConnectionStrings:Crm" "Host=localhost;Port=5432;Database=crm;Username=...;Password=..." --project src/Crm.Api
```

#### Al desplegar

Lo que hay que configurar en AWS Lambda (detrás de CloudFront + API Gateway HTTP API), como variables de entorno o secretos:

1. **Secretos (`Aws__*`)**:
   - En **staging / prod** (Secrets Manager): `Aws__DbSecretId`, `Aws__DbHostOverride` (endpoint de RDS Proxy), `Aws__OriginVerifySecretId` y, si aplica, `Aws__AdminKeySecretId`.
   - En **económica** (Parameter Store): `Aws__ParameterStorePrefix=/crm/eco`.
   - Las Lambdas de webhooks (`Crm.Lambda.WebhookClaim` y `Crm.Lambda.WebhookDeliver`) solo necesitan la conexión a la base, nunca `OriginVerify` ni `Admin:Key`.
2. **`ForwardedHeaders__ForwardLimit=2` y `ForwardedHeaders__TrustAllProxies=true`**: solo en la Lambda API, para extraer la IP real del visitante tras CloudFront + API Gateway (protegido por `OriginVerify:Secret`).
3. **`AllowedHosts`**: el dominio real de la API (cuando exista dominio propio).
4. **`Hsts__MaxAgeDays`**: dejar `1` la primera semana y subirlo a `365` cuando el HTTPS esté probado.
5. **`Webhooks__SqsQueueUrl`**: solo en `Crm.Lambda.WebhookClaim` (URL de la cola `webhook-deliveries`).
6. Opcional: `Webhooks__BatchSize` / `Webhooks__LeaseSeconds` / `Webhooks__TimeoutSeconds` (basta con variables de entorno en Lambda o los valores por defecto; no necesitan Parameter Store), `OTEL_EXPORTER_OTLP_ENDPOINT`, `Observability__TraceSampleRatio` y `RateLimiting`.

## Recorrido con curl

Crea una empresa, un cliente, una nota, una etiqueta y una tarea, y muestra el historial del cliente. Copia y pega el bloque en una terminal bash (en Windows, Git Bash) con la API corriendo.

```bash
BASE=http://localhost:5207

# 1. Alta de la empresa: la API key y la invitación del admin solo aparecen en esta respuesta
ACCOUNT=$(curl -s -X POST $BASE/admin/accounts \
  -H "X-Admin-Key: dev-admin-key-solo-local" -H "Content-Type: application/json" \
  -d '{"name": "Tienda Aurora", "currency": "COP", "ownerEmail": "dueno@tienda.com"}')
API_KEY=$(echo "$ACCOUNT" | sed -E 's/.*"apiKey":"([^"]+)".*/\1/')
INVITATION=$(echo "$ACCOUNT" | sed -E 's/.*"token":"([^"]+)".*/\1/')
echo "API key: $API_KEY"

# 2. Cliente
CUSTOMER_ID=$(curl -s -X POST $BASE/api/customers \
  -H "X-Api-Key: $API_KEY" -H "Content-Type: application/json" \
  -d '{"email": "ana@correo.com", "firstName": "Ana", "tracking": {"utm_source": "instagram"}}' \
  | sed -E 's/^\{"id":([0-9]+).*/\1/')
echo "Cliente: $CUSTOMER_ID"

# 3. Nota
curl -s -X POST $BASE/api/customers/$CUSTOMER_ID/notes \
  -H "X-Api-Key: $API_KEY" -H "Content-Type: application/json" \
  -d '{"body": "Pidio factura a nombre de la empresa", "author": "laura"}'; echo

# 4. Etiqueta
curl -s -X POST $BASE/api/customers/$CUSTOMER_ID/tags \
  -H "X-Api-Key: $API_KEY" -H "Content-Type: application/json" \
  -d '{"name": "vip"}'; echo

# 5. Tarea
curl -s -X POST $BASE/api/tasks \
  -H "X-Api-Key: $API_KEY" -H "Content-Type: application/json" \
  -d "{\"customerId\": $CUSTOMER_ID, \"title\": \"Llamar para confirmar la direccion\", \"dueAt\": \"2026-12-10T10:00:00-05:00\"}"; echo

# 6. Historial del cliente, lo más nuevo primero
curl -s $BASE/api/customers/$CUSTOMER_ID/timeline -H "X-Api-Key: $API_KEY"; echo
```

El historial muestra `task.created`, `customer.tag_added`, `customer.note_added` y `customer.created`.

Y lo mismo desde el lado de una persona: el admin fija su contraseña, crea una key de solo lectura para reportes e invita a alguien de su equipo.

```bash
# 7. El admin acepta su invitación: queda con la sesión abierta en cookies.txt
curl -s -c cookies.txt -X POST $BASE/auth/accept-invitation -H "Content-Type: application/json" \
  -d "{\"token\": \"$INVITATION\", \"password\": \"una frase larga y facil de recordar\"}"; echo

# 8. Una API key de solo lectura para un tablero de reportes
curl -s -b cookies.txt -X POST $BASE/api/api-keys -H "Content-Type: application/json" \
  -d '{"name": "Reportes", "readOnly": true}'; echo

# 9. Invitar a alguien del equipo: el token se le entrega a esa persona
curl -s -b cookies.txt -X POST $BASE/api/users -H "Content-Type: application/json" \
  -d '{"email": "laura@tienda.com", "role": "member"}'; echo
```

## Estructura

```
src/Crm.Domain/          entidades, reglas, eventos de dominio, Specification<T>
src/Crm.Application/     casos de uso, DTOs, interfaces ("puertos")
src/Crm.Infrastructure/  EF Core, repositorios, firma HMAC, proceso en segundo plano
src/Crm.Api/             endpoints, middleware, errores, composición de dependencias
tests/Crm.Tests/         unitarias e integración
src/Crm.Infrastructure/Persistence/Migrations/   esquema: migraciones de EF Core (ver docs/arquitectura.md)
docs/                    arquitectura, decisiones, roadmap y una guía por área de rutas
```

Las dependencias solo apuntan hacia el dominio: Application declara las interfaces e Infrastructure las implementa. Los detalles están en [`docs/arquitectura.md`](docs/arquitectura.md).

## Documentación

| Documento | Contenido |
|---|---|
| [`docs/arquitectura.md`](docs/arquitectura.md) | Capas, flujo de una petición, cómo se guardan los eventos y dónde está cada patrón de diseño. |
| [`docs/decisiones.md`](docs/decisiones.md) | Qué se eligió, qué se descartó y por qué. |
| [`docs/observabilidad.md`](docs/observabilidad.md) | Logs, catálogo de eventos, métricas, trazas, health checks, cómo verlo en local y en CloudWatch, consultas y alarmas. |
| [`docs/roadmap.md`](docs/roadmap.md) | Qué falta y en qué orden lo haría. |
| [`docs/api/`](docs/api/) | Una guía por área: [cuentas y API keys](docs/api/cuentas.md), [usuarios y sesión](docs/api/usuarios-y-sesion.md), [clientes](docs/api/clientes.md), [línea de tiempo](docs/api/linea-de-tiempo.md), [etiquetas y notas](docs/api/etiquetas-y-notas.md), [tareas](docs/api/tareas.md), [órdenes](docs/api/ordenes.md) y [webhooks](docs/api/webhooks.md). |

## Fuera de alcance

La tienda en línea (catálogo, carrito, inventario, pagos y envíos), la infraestructura en la nube, segmentos guardados, envío de correos (las invitaciones se entregan a mano), segundo factor de autenticación e interfaz gráfica.
