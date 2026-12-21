# Arquitectura

La solución tiene siete proyectos, y las dependencias solo apuntan hacia el dominio. El negocio no sabe que existe Postgres, ni ASP.NET, ni EF Core, ni AWS.

```mermaid
flowchart LR
    Api[Crm.Api<br/>endpoints, middleware,<br/>Lambda HTTP API]
    Claim[Crm.Lambda.WebhookClaim<br/>reclama entregas]
    Deliver[Crm.Lambda.WebhookDeliver<br/>entrega mensajes SQS]
    App[Crm.Application<br/>casos de uso, DTOs,<br/>puertos]
    Infra[Crm.Infrastructure<br/>EF Core, repositorios,<br/>HMAC, AWS config, WorkerHost]
    Dom[Crm.Domain<br/>entidades, reglas,<br/>eventos, Specification]
    Api --> App
    Api --> Infra
    Claim --> App
    Claim --> Infra
    Deliver --> App
    Deliver --> Infra
    Infra --> App
    App --> Dom
```

| Proyecto | Contiene | Referencia a |
|---|---|---|
| `Crm.Domain` | Entidades con sus reglas, enums, `DomainException`, eventos de dominio, `Specification<T>` | nada |
| `Crm.Application` | Un servicio por área (incluidos `AuthService`, `UserService` y `ApiKeyService`), DTOs, interfaces de repositorios y servicios externos, `NotFoundException`, `ConflictException`, `WebhookClaimer` y `WebhookDeliverer` | Domain |
| `Crm.Infrastructure` | `CrmDbContext`, repositorios, especificaciones que usan EF, hasher de API keys, hasher de contraseñas, claves de Data Protection, firma HMAC, sender HTTP de webhooks con bloqueo de SSRF, cola SQS (`SqsWebhookQueue`), configuración AWS (`AddAwsConfiguration` para Parameter Store y Secrets Manager) y `WorkerHost` | Application |
| `Crm.Api` | `Program.cs`, hosting AWS Lambda (`AddAWSLambdaHosting`), middleware de `OriginVerify` (`X-Origin-Verify`), autenticación (API key o sesión), cookie de sesión, filtros de permisos, manejador de excepciones, endpoints por área, transformador de OpenAPI | Application, Infrastructure |
| `Crm.Lambda.WebhookClaim` | Lambda disparada por EventBridge Scheduler cada minuto; reclama entregas vencidas y pasa sus ids a `IWebhookQueue` | Application, Infrastructure |
| `Crm.Lambda.WebhookDeliver` | Lambda disparada por SQS con `ReportBatchItemFailures`; recibe ids de entrega y llama a `WebhookDeliverer` | Application, Infrastructure |
| `Crm.Tests` | Pruebas unitarias e integración | todos |

**La regla central:** Application declara las interfaces (`ICustomerRepository`, `IWebhookSender`…) e Infrastructure las implementa. Por eso reclamar y entregar webhooks se prueban enteros con dobles falsos, y por eso las reglas del dominio se prueban sin base de datos.

---

## Flujo de una petición

Por ejemplo, `POST /api/customers/42/tags` con `{"name": "vip"}`:

```mermaid
sequenceDiagram
    participant C as Cliente HTTP
    participant M as ApiKeyMiddleware
    participant E as Endpoint
    participant S as CustomerService
    participant D as Customer (dominio)
    participant DB as CrmDbContext / Postgres

    C->>M: X-Api-Key: crm_...
    M->>DB: busca el SHA-256 de la key (sin filtro de cuenta)
    M->>M: CurrentAccount.Set(accountId)
    M->>E: sigue
    E->>S: AddTagAsync(42, "vip")
    S->>DB: cliente 42 (filtro: account_id = cuenta actual)
    S->>D: customer.AddTag(tag)
    D->>D: valida y levanta customer.tag_added
    S->>DB: IUnitOfWork.SaveChangesAsync()
    DB-->>C: 200 ["vip"]
```

0. **Antes de todo**, `UseForwardedHeaders` pone en `RemoteIpAddress` la IP real del cliente (con `ForwardLimit` y `TrustAllProxies` configurables para CloudFront + API Gateway), `SecurityHeadersMiddleware` deja programadas las cabeceras de seguridad (ver [Cabeceras de seguridad](#cabeceras-de-seguridad)) y `RequestLoggingMiddleware` empieza a medir: al terminar escribe un log con la ruta, el código, la duración, la empresa y la IP, y agrega el encabezado `X-Trace-Id`. Va por fuera del manejador de excepciones para ver también los 500. Justo después de `UseExceptionHandler()`, `OriginVerifyMiddleware` exige la cabecera secreta `X-Origin-Verify` (si `OriginVerify:Secret` está configurado) y responde 403 si falta, no coincide o viene duplicada, antes de tocar autenticación o base de datos. Detalles en [observabilidad](observabilidad.md).
1. **`ApiKeyMiddleware`** solo actúa en `/api`. Calcula el SHA-256 de `X-Api-Key`, busca una key activa y guarda su cuenta en `CurrentAccount`, un servicio con vida por petición. Sin key válida responde 401, registra el rechazo con su motivo y la IP, y la petición no sigue. Si no llega key, usa la cookie de sesión (ver [Autenticación](#autenticación)). Con la cuenta resuelta, abre un scope de logs y etiqueta la traza con `AccountId`, para que todo lo que se registre después diga de qué empresa era. Enseguida, `UseRateLimiter` cuenta la petición contra el límite de esa key o de ese usuario; si lo superó, responde 429 y la petición no sigue (ver [Límite de peticiones](#límite-de-peticiones)).
2. **El endpoint** solo traduce HTTP: recibe el DTO, llama al servicio y elige el código de respuesta. No tiene lógica de negocio.
3. **El servicio** carga el aggregate con el repositorio, llama a sus métodos y guarda con `IUnitOfWork`. Nunca escribe eventos: los levanta el dominio y los recoge el DbContext.
4. **El dominio** valida. Si una regla no se cumple lanza `DomainException`.
5. **`ApiExceptionHandler`** convierte las excepciones en respuestas con un solo formato `{ title, status, traceId }`: `DomainException` → 400, `NotFoundException` → 404, `ConflictException` → 409, `TooManyAttemptsException` → 429 con el encabezado `Retry-After`, cualquier otra → 500 con mensaje genérico y el detalle en el log.

---

## Autenticación

Hay dos credenciales y un solo lugar que las resuelve, `ApiKeyMiddleware`:

| Credencial | Quién la usa | Qué deja en `CurrentAccount` |
|---|---|---|
| `X-Api-Key` | Integraciones (la tienda, un ERP) | Solo la cuenta. `ICurrentUser.UserId` queda en null. |
| Cookie `crm_session` | Personas en el dashboard | La cuenta, el usuario y su rol. |

1. `UseAuthentication()` lee la cookie (si la hay) y la descifra con Data Protection. Solo trae tres datos: usuario, cuenta y `session_version`.
2. Si llegó `X-Api-Key`, manda la key: se autentica como siempre y, si es de solo lectura, todo lo que no sea `GET`/`HEAD` recibe 403.
3. Si no, el middleware busca al usuario en la base y comprueba que siga activo, que sea de esa cuenta y que su `session_version` coincida con la de la cookie. Así desactivar a alguien, cambiarle el rol o la contraseña tiene efecto en su siguiente petición. Si no coincide, borra la cookie y responde 401.
4. Los permisos se declaran en cada ruta con `.RequireUserSession()` y `.RequireAdmin()` (`EndpointAccessFilters`). `/api/users`, `/api/api-keys` y `/api/webhooks` exigen sesión de admin: una API key nunca puede crear keys, dar acceso a nadie ni decidir a qué URL salen los datos de los clientes.

Las rutas de `/auth` (login, logout, aceptar invitación) están fuera de `/api` porque se usan antes de tener sesión. Las claves de Data Protection viven en la tabla `data_protection_keys`, para que todas las instancias lean las mismas cookies y un despliegue no cierre las sesiones.

---

## Límite de peticiones

Todas las empresas comparten la misma API y la misma base. Sin límite, una integración con un bug que entra en bucle, o una key filtrada, haría lenta la API para todas. El límite lo pone el middleware de ASP.NET Core (`AddRateLimiter`), configurado en `Security/RateLimitingExtensions.cs`:

| Límite | Dónde aplica | Contador | Por defecto |
|---|---|---|---|
| `ApiKey` | Todo `/api` con `X-Api-Key` | Uno por key: dos keys de la misma empresa no se suman. | 600 por minuto |
| `Session` | Todo `/api` con la cookie de sesión | Uno por usuario. | 300 por minuto |
| `AnonymousIp` | `POST /auth/login`, `POST /auth/accept-invitation`, `POST /admin/accounts` | Uno por IP (la real, ver `ClientAddress`). | 10 por minuto |

- **Orden.** `UseRateLimiter` va después de `ApiKeyMiddleware`: el límite de `/api` es por credencial y hay que saber quién llama. Una petición sin credencial válida ya salió con 401 y no gasta el contador de nadie.
- **Ventana fija y sin cola.** Al terminar el minuto, el contador vuelve a cero. Quien se pasa recibe 429 enseguida, con `Retry-After` en segundos y el cuerpo de error de siempre, en vez de quedarse esperando con la conexión abierta.
- **Por IP solo donde no hay credencial.** En `/api` una oficina entera puede salir por la misma IP, así que limitar por IP castigaría a todos sus usuarios; por eso allí cuenta la credencial. El límite por IP del login complementa el bloqueo por email (`LoginThrottle`): ese frena muchas contraseñas contra un email, este una contraseña contra muchos emails.
- **Configuración.** Sección `RateLimiting` (`ApiKey`, `Session`, `AnonymousIp`, cada una con `PermitLimit` y `WindowSeconds`). Se lee en cada petición, así que un cambio vale sin reiniciar, desde la ventana siguiente.
- **Rastro.** Cada rechazo deja el log `2004 RateLimited` con el límite, la cuenta, el id de la key o del usuario y la IP (nunca la key), y suma `crm.ratelimit.rejections{limit}` (ver [observabilidad](observabilidad.md)).
- **`/health` no tiene límite**: el balanceador lo consulta cada pocos segundos.

**Límites conocidos.** Los contadores viven en la memoria de cada instancia: con dos instancias, una key puede llegar al doble antes de recibir 429. Para que sea exacto con varias instancias hay que mover los contadores a Redis (ElastiCache). Una key que ya superó su límite sigue costando la búsqueda de su hash en la base, porque hay que saber de quién es antes de contarla. Las inundaciones masivas por IP se frenan antes de llegar a la API, con AWS WAF delante del balanceador (ver [roadmap](roadmap.md)).

---

## Cabeceras de seguridad

Toda respuesta de la API, también los 401, 404, 429 y 500, lleva estas cabeceras (`Security/SecurityHeadersMiddleware.cs` y `SecurityHeadersExtensions.cs`):

| Cabecera | Valor | Qué evita |
|---|---|---|
| `Cache-Control` | `no-store` | Que el navegador o una caché intermedia (CloudFront, un proxy) guarde respuestas con datos de clientes. En un equipo compartido, el botón "atrás" las mostraría; una caché cuya clave no incluya la API key o la cookie entregaría los datos de una empresa a otra. |
| `X-Content-Type-Options` | `nosniff` | Que el navegador "adivine" el tipo y trate como HTML un JSON con texto de un usuario (una nota con `<script>`). |
| `Cross-Origin-Resource-Policy` | `same-origin` | Que otra web cargue respuestas de la API como imagen o script. |
| `Strict-Transport-Security` | `max-age=86400` por defecto (`Hsts:MaxAgeDays` e `Hsts:IncludeSubDomains`) | Que alguien en la red (un wifi público) rebaje la conexión a HTTP. Solo fuera de Desarrollo y solo por HTTPS. Detrás del balanceador vale `X-Forwarded-Proto`, si viene de un proxy de confianza. |

Además, Kestrel no envía la cabecera `Server`.

- **HSTS empieza corto.** Mientras dura, si el certificado del dominio falla, el navegador no deja entrar ni con el botón de "continuar", y con `IncludeSubDomains` cualquier subdominio sin HTTPS deja de abrir. Por eso arranca en 1 día y sin subdominios, y se sube a 365 días por configuración cuando el HTTPS ya probó ser estable. Con `Hsts:MaxAgeDays = 0` el navegador olvida la regla en su siguiente visita.
- **En `OnStarting`.** Las tres primeras se escriben justo antes de enviar los encabezados, no al entrar la petición, porque el manejador de excepciones limpia los encabezados al armar un 404 o un 500.
- **Lo que no está, y por qué.** CSP, `X-Frame-Options`/`frame-ancestors` y `Referrer-Policy` protegen páginas: un JSON no se muestra como página, no tiene botones que enmarcar ni enlaces que sigan. Esas van en el front, en la *response headers policy* de CloudFront (ver [roadmap](roadmap.md)). `X-XSS-Protection` y `Expect-CT` están obsoletas. Ver [decisiones](decisiones.md#cabeceras-de-seguridad-solo-las-que-tienen-efecto-en-una-api).

---

## Aislamiento entre empresas

- Toda entidad que pertenece a una empresa implementa `IAccountScoped`. `CrmDbContext` recorre el modelo y le aplica un filtro global con nombre: `AccountId == CurrentAccountId`. Las tablas sin `account_id` (`customer_tags`, `webhook_deliveries`) se filtran a través de la entidad de la que dependen. `login_attempts` es global a propósito: cuenta intentos por email antes de saber a qué empresa pertenece (o si existe), no es una entidad de EF y solo se escribe con SQL directo desde `LoginAttemptRepository`.
- `CurrentAccountId` es una propiedad del contexto, no un valor capturado al construir el modelo: EF la evalúa en cada consulta. Si nadie se autenticó vale 0 y no se ve nada.
- `Customer` tiene además un segundo filtro con nombre, `DeletedAt == null`, para el borrado lógico.
- `IgnoreQueryFilters()` solo se usa donde todavía no hay cuenta o no debe haberla, siempre a propósito: la búsqueda de la API key, las búsquedas de usuario que averiguan la cuenta (login, invitación, validar la sesión), la comprobación de que un email no exista en ninguna empresa y reclamar y entregar webhooks (son procesos del sistema).
- `AccountIsolationTests` comprueba sobre el DbContext que cada tabla con cuenta solo devuelve filas de la cuenta actual, que con cuenta 0 no devuelve nada, y falla si alguien agrega una entidad `IAccountScoped` sin incluirla en la prueba.

---

## Qué pasa al guardar

`CrmDbContext` implementa `IUnitOfWork`. Su `SaveChangesAsync` hace esto:

```mermaid
flowchart TD
    A[Recoge los aggregates con eventos pendientes<br/>y les limpia la lista] --> B{¿Hay eventos?}
    B -- no --> Z[Un guardado normal]
    B -- sí --> C[Abre una transacción<br/>o reutiliza la que ya hay]
    C --> D[Primer guardado: el cambio<br/>Las filas nuevas reciben su Id]
    D --> E[Cada evento se convierte en una fila de events<br/>payload en JSON camelCase]
    E --> F[Busca suscripciones activas de las cuentas de esos eventos<br/>y crea una entrega pending por cada una que coincida]
    F --> G[Segundo guardado y commit]
    G --> H[Todo o nada]
```

- **Dos guardados** porque el evento `customer.created` necesita el Id del cliente, y ese Id lo genera Postgres al insertar. Por eso `DomainEvent` recibe funciones y no valores: el payload se calcula después del primer guardado.
- **Una sola transacción:** si el segundo guardado falla, el rollback deshace también el primero. Una prueba fuerza esa falla con un interceptor de EF y comprueba que no queda ni el cliente ni su evento.
- Una violación de unicidad de Postgres (SQLSTATE 23505) se traduce a `ConflictException` (409).

---

## El esquema vive en las migraciones

Las configuraciones de `Crm.Infrastructure/Persistence/Configurations` describen todo el esquema (columnas, índices, `CHECK`, `ON DELETE`, valores por defecto) y las migraciones de `Persistence/Migrations` lo aplican. Las pruebas de integración crean su base con esas mismas migraciones (`MigrateAsync` en `CrmApiFactory`). El porqué está en [decisiones](decisiones.md#el-esquema-en-migraciones-de-ef-core).

- Cada entidad declara `ToTable(...)` y una convención pasa los nombres de propiedad a snake_case (`PostalCode` → `postal_code`).
- Otra convención nombra claves primarias y foráneas como Postgres (`accounts_pkey`, `users_account_id_fkey`). Índices y `CHECK` se nombran a mano.
- Los enums se guardan como texto en minúsculas con un `ValueConverter`, y su `CHECK` sale del enum (`EnumCheck`).
- La base valida por su cuenta lo esencial (`CHECK` de totales, índices únicos parciales). Si el código tiene un error, la base lo frena.
- Una columna `boolean` con `DEFAULT true` necesita `HasSentinel(true)`. Sin él, EF trata el `false` de C# como "sin asignar", no lo envía en el `INSERT` y la base guarda `true`.

### Cambiar el esquema

Las herramientas son locales al repositorio: `dotnet tool restore` instala `dotnet-ef` en la versión de `dotnet-tools.json`.

1. Cambiar la entidad o su configuración.
2. Generar la migración y **leerla** antes de guardarla, sobre todo si borra o renombra columnas (EF no distingue un renombre de borrar y crear, y lo segundo pierde los datos):
   ```bash
   dotnet ef migrations add NombreDelCambio --project src/Crm.Infrastructure --startup-project src/Crm.Infrastructure
   ```
3. Aplicarla a la base local:
   ```bash
   dotnet ef database update --project src/Crm.Infrastructure --startup-project src/Crm.Infrastructure \
     --connection "Host=localhost;Port=5433;Database=crm;Username=crm;Password=crm"
   ```
4. `dotnet test`. `MigrationTests` falla si el modelo cambió y falta la migración.

Una migración ya aplicada en algún servidor no se edita: el cambio va en una migración nueva. Lo que EF no sepa expresar va como `migrationBuilder.Sql(...)` dentro de la migración.

### Al desplegar

La migración corre como un paso aparte, **antes** de la nueva versión de la API y nunca al arrancarla: con varias instancias, todas intentarían migrar a la vez, y la API no necesita permiso para cambiar tablas.

```bash
# En CI: un ejecutable con todas las migraciones; no necesita el SDK en el servidor.
dotnet ef migrations bundle --project src/Crm.Infrastructure --startup-project src/Crm.Infrastructure \
  --self-contained -r linux-x64 -o efbundle

# En el despliegue: aplica solo las pendientes. Correrlo dos veces no hace nada.
./efbundle --connection "$CRM_MIGRATOR_CONNECTION"
```

El bundle se conecta con un usuario de base distinto al de la API: el migrador es dueño de las tablas y la API solo lee y escribe filas. Así, una inyección de SQL en la API no puede borrar ni alterar tablas.

```sql
CREATE ROLE crm_migrator LOGIN PASSWORD '...';
CREATE ROLE crm_app      LOGIN PASSWORD '...';
GRANT CONNECT ON DATABASE crm TO crm_migrator, crm_app;
GRANT USAGE, CREATE ON SCHEMA public TO crm_migrator;
GRANT USAGE ON SCHEMA public TO crm_app;
-- Las tablas que cree el migrador quedan con permisos de filas para la API, también las futuras.
ALTER DEFAULT PRIVILEGES FOR ROLE crm_migrator IN SCHEMA public
  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO crm_app;
ALTER DEFAULT PRIVILEGES FOR ROLE crm_migrator IN SCHEMA public
  GRANT USAGE, SELECT ON SEQUENCES TO crm_app;
```

Si una migración falla, el bundle se detiene y la API anterior sigue funcionando con el esquema anterior. Por eso un cambio que rompe a la versión vieja (borrar o renombrar una columna que aún lee) se hace en dos despliegues: primero el código que ya no la usa, después la migración que la quita.

---

## Patrones de diseño

| Patrón | Dónde | Para qué |
|---|---|---|
| Factory method | `Customer.Create`, `Tag.Create`, `CrmTask.Create`, `Order.Create`, `WebhookSubscription.Create`, `User.Invite`… | Nunca existe una entidad inválida: el constructor es privado y `Create` valida. |
| Repository | `ICustomerRepository` y similares en Application; implementaciones en Infrastructure | El negocio pide "el cliente 42", no escribe SQL. |
| Unit of Work | `IUnitOfWork`, implementado por `CrmDbContext` | Un caso de uso guarda todo junto o nada. |
| Specification | `Specification<T>` con `ToExpression`, `And` y `All`; especificaciones de texto, estado y etiqueta en Domain; tracking y `minSpent` en Infrastructure | Cada filtro es una clase combinable que EF traduce a SQL. |
| Domain events (Observer) | `AggregateRoot.Raise`; el DbContext los recoge al guardar | El dominio anuncia qué pasó sin saber quién escucha. |
| Outbox | `events` y `webhook_deliveries` en la misma transacción que el cambio; las entregas se reservan con `locked_until` antes de enviarse | Nunca se avisa de algo que no se guardó, y dos procesos no envían la misma entrega. |
| Strategy | `IApiKeyHasher`, `IWebhookSigner`, `IPasswordHasher`, `IWebhookQueue` | Cambiar el algoritmo, o cómo llegan las entregas reclamadas a quien las envía (en memoria hoy, SQS mañana), sin tocar a quien lo usa. |
| Adapter | `IWebhookSender`: `HttpWebhookSender`, con el bloqueo de SSRF en `WebhookEgressPolicy`. `IdentityPasswordHasher` envuelve el `PasswordHasher` de ASP.NET Core Identity | Quien lo usa no depende de la librería ni del medio. |
| Endpoint filters | `RequireUserSession()`, `RequireAdmin()` | Los permisos se declaran en la ruta, no con un `if` dentro de cada handler. |
| Middleware (cadena de responsabilidad) | `RequestLoggingMiddleware`, `ApiKeyMiddleware` | Lo que aplica a toda petición (medir y registrar, autenticar) se hace una vez y no en cada endpoint. |
| Dependency Injection | `AddApplication`, `AddInfrastructure`, `AddCrmHealthChecks`, `AddOpenTelemetryIfConfigured` y `Program.cs` como único punto de composición | Las piezas se conectan en un solo lugar. |

---

## Aggregates

| Aggregate | Incluye | Por qué ese límite |
|---|---|---|
| `Customer` | `Address`, `CustomerNote`, `CustomerTag` | Reglas que necesitan ver todo junto: una dirección por defecto por tipo, una etiqueta no se repite. |
| `CrmTask` | — | Se crea, se lista y se completa sin tocar al cliente. |
| `Order` | `OrderItem` | Los totales dependen de los ítems; un ítem no existe sin su orden. |
| `Account` | — | Raíz de cada empresa. |
| `User` | — | Sus reglas (invitación, versión de sesión) solo dependen de él. El bloqueo por intentos no está aquí sino en `login_attempts`, por email, para aplicarse también a emails sin cuenta. Que quede al menos un admin lo comprueba el servicio, porque necesita ver a los demás usuarios. |

`Tag`, `ApiKey`, `TimelineEvent`, `WebhookSubscription` y `WebhookDelivery` son entidades con su propio ciclo de vida, pero sin eventos de dominio.
