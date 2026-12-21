# Decisiones de diseño

Registro de las decisiones que no son obvias leyendo el código: qué elegí, qué descarté y por qué.

---

## La empresa sale de la API key, nunca de la petición

**Decisión.** Ninguna ruta de `/api` recibe un `account_id`. El middleware calcula el hash de `X-Api-Key`, encuentra la empresa y la guarda en un servicio con vida por petición.

**Por qué.** Si la cuenta viniera en la URL o en el cuerpo, bastaría con cambiar un número para leer datos de otra empresa, y cada endpoint tendría que comprobar que coincide con la key. Al deducirla de la key, la única forma de actuar como otra empresa es tener su key.

---

## Aislamiento con un filtro global por convención

**Decisión.** `CrmDbContext` aplica `AccountId == CurrentAccountId` a toda entidad que implementa `IAccountScoped`, recorriendo el modelo. No hay un `WHERE account_id = ...` escrito en cada consulta.

**Por qué.** Un `WHERE` que hay que acordarse de escribir es un `WHERE` que alguien va a olvidar. Con la convención, una entidad nueva queda aislada sin hacer nada, y `AccountIsolationTests` falla si se agrega una sin cubrir. Uso filtros con nombre (EF Core 10) para que el de cuenta y el de borrado lógico sean independientes.

**Trampa evitada.** El filtro lee `CurrentAccountId` como propiedad del contexto. Si capturara el valor al construir el modelo, que se construye una sola vez, todas las peticiones verían la cuenta de la primera.

---

## 404 y no 403 para recursos de otra empresa

**Decisión.** Pedir un cliente, una orden o una tarea de otra empresa responde 404, igual que si no existiera.

**Por qué.** Un 403 confirma que el Id existe. Recorriendo Ids se podría contar cuántos clientes tienen las demás empresas o cuándo crecen. Con el filtro global, para la consulta un recurso ajeno simplemente no existe, y la respuesta lo refleja.

---

## API keys con SHA-256 y no con bcrypt

**Decisión.** Guardo el SHA-256 de la key y un prefijo de 12 caracteres. La key en claro aparece una sola vez, en la respuesta del alta.

**Por qué.** bcrypt o Argon2 existen para contraseñas, que las personas eligen adivinables: hacen lento cada intento de un diccionario. Una key de 256 bits aleatorios no tiene diccionario posible, y un hash rápido permite validarla en cada petición sin sumar latencia. Si roban la base, los hashes no sirven para entrar.

---

## El esquema en migraciones de EF Core

**Decisión.** El esquema lo describen las configuraciones de EF (`Persistence/Configurations`) y se aplica con migraciones (`Persistence/Migrations`). Al desplegar corre un `migrations bundle` antes de la API.

**Antes.** La fuente de verdad era `db/crm.sql`, escrito a mano, y EF solo mapeaba. El esquema se leía de una vez, pero un cambio solo se podía aplicar recreando la base: con datos reales eso no sirve.

**Por qué EF y no DbUp o Flyway.** Con scripts numerados habría que escribir a mano cada cambio y mantenerlo a la par del modelo de C#, y nada avisa si los dos divergen. Con migraciones, EF compara el modelo con el último snapshot y genera el cambio; una prueba (`MigrationTests`) falla si alguien cambia una entidad y no crea la migración.

**Que la base siga defendiendo sus reglas.** Lo que antes estaba solo en SQL pasó a las configuraciones: `CHECK` de totales (`HasCheckConstraint`), índices únicos parciales (`HasFilter`), GIN `jsonb_path_ops`, `ON DELETE` y valores por defecto. El `CHECK` de cada enum sale del propio enum (`EnumCheck`), así que agregar un valor obliga a migrar.

**Mismos nombres que antes.** Una convención nombra las claves como Postgres (`accounts_pkey`, `users_account_id_fkey`) y los índices se nombran a mano. El nombre de la restricción violada aparece en el mensaje del 409, así que no debía cambiar. Se comprobó con `pg_dump --schema-only` de una base creada con el SQL original y otra creada con la migración `Inicial`: la única diferencia funcional es un índice nuevo en `api_keys.created_by_user_id`, que EF pide para la FK. Los `UNIQUE` quedaron como índices únicos con el mismo nombre, y Postgres informa igual el error.

**Costo.** Las reglas de la base quedan repartidas entre varias configuraciones de C# y no en un archivo que se lea de corrido. Para ver el esquema completo: `dotnet ef migrations script`.

---

## Borrado lógico de clientes

**Decisión.** `DELETE /api/customers/{id}` marca `deleted_at`. El email es único solo entre clientes no borrados (índice único parcial).

**Por qué.** El historial, las notas y las órdenes del cliente siguen siendo verdad aunque el cliente se borre. Borrar la fila los dejaría sin dueño o los arrastraría en cascada. El índice parcial permite que la persona vuelva a registrarse con el mismo email.

---

## Sin MediatR, AutoMapper ni FluentValidation

**Decisión.** Un servicio por área llamado directamente desde el endpoint, mapeo a DTO escrito a mano y validación en las entidades.

**Por qué.** Cada librería añade una capa de indirección que hay que explicar y depurar. Con ocho áreas, un servicio por área es fácil de seguir; el mapeo a mano es poco y el compilador lo revisa; y la validación vive donde vive la regla: en el factory method de la entidad, que es el único camino para crearla.

---

## Idempotencia donde repetir es normal, error donde no

**Decisión.** Poner una etiqueta que ya está, bloquear a un bloqueado, quitar una etiqueta que no está o fijar el mismo consentimiento no cambian nada ni registran eventos. Completar una tarea ya completada, en cambio, responde 400.

**Por qué.** Las primeras describen un estado deseado ("que tenga la etiqueta"), y repetirlas es inofensivo: una integración que reintenta no tiene que comprobar antes. Completar describe un hecho que ocurre una vez; intentarlo de nuevo indica datos viejos o un doble clic, y conviene avisar.

---

## Las fechas siempre en UTC

**Decisión.** Todas las fechas son `DateTimeOffset` en UTC. Las que llegan de fuera (`dueAt`, `placedAt`) se convierten con `ToUniversalTime()` en el dominio.

**Por qué.** Npgsql solo acepta offset cero para `timestamptz`, y comparar fechas con distintas zonas es una fuente clásica de errores. Convertir en el dominio deja claro dónde ocurre.

---

## Filtro `minSpent` con una subconsulta correlacionada

**Contexto.** `GET /api/customers?minSpent=100000` debe devolver los clientes cuyo total gastado (suma de sus órdenes `paid`, `shipped` y `delivered`) sea al menos ese valor, combinado con los demás filtros y con paginación.

**Decisión.** `CustomerMinSpentSpecification` genera una subconsulta correlacionada dentro del `WHERE` de clientes:

```sql
SELECT ... FROM customers AS c
WHERE c.account_id = @cuenta AND c.deleted_at IS NULL
  AND COALESCE((
      SELECT COALESCE(sum(o.total), 0.0)
      FROM orders AS o
      WHERE o.account_id = @cuenta AND o.customer_id = c.id
        AND o.status IN ('paid', 'shipped', 'delivered')
  ), 0.0) >= @min
ORDER BY c.created_at DESC, c.id DESC
LIMIT @pageSize OFFSET @skip
```

**Por qué.**
- **Se combina con todo lo demás.** Es una `Specification<Customer>` más, así que se suma con `And` a texto, etiqueta, estado y tracking, y la paginación y el `total` siguen funcionando igual. Un `JOIN ... GROUP BY ... HAVING` habría obligado a reescribir la consulta del listado entero.
- **Los clientes sin órdenes cuentan como 0.** El `COALESCE` hace que `minSpent=0` devuelva a todos. Con un `INNER JOIN` desaparecerían los clientes que nunca compraron.
- **No hay filas duplicadas.** Un `JOIN` con órdenes repite cada cliente una vez por orden, y habría que agrupar o usar `DISTINCT` antes de paginar.
- **Usa índices que ya existen.** Postgres resuelve la subconsulta con el índice `ix_orders_customer (customer_id, placed_at)`.
- **Aislamiento incluido.** La subconsulta parte del `DbSet<Order>` del mismo contexto, así que el filtro global por cuenta también se le aplica (`o.account_id = @cuenta`).

**Alternativas descartadas.**
- **Calcular en memoria:** traer los clientes y sus órdenes y filtrar en C#. Rompe la paginación (hay que traer todo para saber qué página toca) y no escala.
- **Columna `total_spent` en `customers`, mantenida al guardar órdenes:** la lectura sería más rápida, pero cada cambio de estado tendría que recalcularla, y un error dejaría el dato desincronizado. Sin un problema de rendimiento medido, prefiero calcular sobre la fuente de verdad. Es la primera optimización que haría si el listado se volviera lento con muchos clientes.

---

## Resumen de compras con una consulta agregada

**Decisión.** `ordersCount`, `totalSpent` y `lastOrderAt` salen de una sola consulta:

```sql
SELECT count(*), COALESCE(sum(o.total) FILTER (WHERE o.status IN ('paid','shipped','delivered')), 0), max(o.placed_at)
FROM orders AS o WHERE o.account_id = @cuenta AND o.customer_id = @id
GROUP BY o.customer_id
```

**Por qué.** Cargar las órdenes en memoria para sumarlas costaría más con cada compra del cliente; la base hace la suma sobre un índice y devuelve tres números. `FILTER` permite contar todas las órdenes y sumar solo las que cuentan como gasto en la misma pasada.

---

## Idempotencia de órdenes por `externalId`

**Decisión.** `POST /api/orders` responde 201 la primera vez y 200 con la orden existente si el `externalId` ya estaba registrado en la empresa. Si dos reintentos llegan a la vez y el índice único rechaza el segundo, leo la orden ganadora y respondo 200 en vez de 409.

**Por qué.** La tienda reintenta cuando no recibe respuesta. Para ella, un reintento que choca con otro reintento sigue siendo "la orden ya está": devolver 409 la obligaría a manejar un caso que no es un error.

---

## Personas con sesión, integraciones con API key

**Decisión.** Las personas entran con email y contraseña y reciben una cookie de sesión. Las integraciones siguen con `X-Api-Key`. Las dos credenciales las resuelve el mismo middleware, y el resto de la API solo ve `ICurrentAccount`.

**Por qué.** Un dashboard en el navegador no debe guardar una API key: quedaría en el JavaScript o en `localStorage`, al alcance de cualquier script de la página. Además, una key no dice quién hizo cada cosa ni se puede quitar a una sola persona.

---

## Cookie HttpOnly y no un JWT

**Decisión.** La sesión es una cookie `crm_session` HttpOnly, SameSite=Strict y Secure, cifrada con ASP.NET Core Data Protection. El dashboard y la API se publican bajo el mismo dominio (en AWS, una distribución de CloudFront que manda `/api` y `/auth` al balanceador y el resto al dashboard).

**Por qué.** Un JWT en el navegador vive en `localStorage` o en memoria, y lo puede leer cualquier script de la página. La cookie HttpOnly no. Con el mismo dominio, `SameSite=Strict` frena CSRF sin tokens antiforgery y no hace falta CORS.

**Descartado.** JWT con refresh tokens: más piezas (rotación, revocación, almacenamiento) para un beneficio que aquí no aplica, porque no hay varios servicios que tengan que validar el token por su cuenta.

---

## La sesión se valida contra la base en cada petición

**Decisión.** La cookie solo lleva usuario, cuenta y `session_version`. En cada petición el middleware busca al usuario por su Id y comprueba que siga activo y que la versión coincida. Desactivar, cambiar el rol, cambiar la contraseña o restablecerla suben la versión.

**Por qué.** Una cookie de 8 horas que solo se valida por su firma seguiría abriendo la puerta a alguien que ya no trabaja en la empresa. El costo es una consulta por clave primaria por petición, a cambio de que quitar un acceso sea inmediato.

---

## Contraseñas con el `PasswordHasher` de Identity, sin Identity completo

**Decisión.** `IdentityPasswordHasher` envuelve `PasswordHasher<T>` de `Microsoft.Extensions.Identity.Core` (PBKDF2-HMAC-SHA512, sal aleatoria, 100.000 iteraciones). No uso `UserManager`, `SignInManager` ni sus tablas.

**Por qué.** Escribir un hash de contraseñas propio es la forma más segura de equivocarse. El de Identity está auditado y guarda su versión dentro del hash, así que se puede subir el costo más adelante sin invalidar los existentes. El resto de Identity trae un esquema de tablas y una forma de trabajar que no encajan con el esquema propio ni con los usuarios por empresa.

**Reglas.** Mínimo 12 caracteres y máximo 128, sin exigir mayúsculas ni símbolos (NIST 800-63B). Tras 5 intentos sin éxito, el email queda bloqueado 15 minutos y el login responde 429 con `Retry-After`, tenga cuenta o no. El contador vive en `login_attempts` por email, se incrementa con un `INSERT ... ON CONFLICT` atómico antes de verificar la contraseña (para que las peticiones simultáneas no se cuelen) y es una de las dos consultas del proyecto en SQL directo (la otra es reclamar entregas de webhooks): EF no tiene un equivalente atómico. Los demás fallos de credenciales responden el mismo 401, que verifica contra un hash de relleno cuando el email no existe, para no revelar qué emails tienen cuenta ni por el mensaje ni por el tiempo de respuesta.

---

## Invitaciones sin correo

**Decisión.** Invitar a alguien devuelve un token de un solo uso, válido 72 horas, que el admin entrega a la persona. Reenviar la invitación también sirve para restablecer una contraseña olvidada: anula la anterior y cierra las sesiones.

**Por qué.** Enviar correos exige un proveedor, plantillas, dominio verificado y manejar rebotes. Con el token, el flujo completo funciona hoy, y cuando haya correo el mismo token viajará en un enlace.

---

## Email único en todo el sistema

**Decisión.** Un usuario pertenece a una sola empresa y su email es único entre todas.

**Por qué.** El login no necesita preguntar a qué empresa se quiere entrar, y la empresa sale del usuario igual que sale de la API key. Si un día una persona necesita estar en varias empresas, el cambio es una tabla de membresías y un paso para elegir la empresa.

---

## API keys con nombre y solo lectura, gestionadas solo por admins con sesión

**Decisión.** Cada key tiene un nombre y puede ser de solo lectura. Crearlas, listarlas y revocarlas exige sesión de un admin; con una API key esas rutas responden 403.

**Por qué.** Con varias integraciones hay que saber cuál revocar. Solo lectura cubre el caso más común (un reporte o un tablero externo) y se aplica en el middleware según el método HTTP, sin tocar cada endpoint. Si una key pudiera crear otras, una key filtrada serviría para fabricarse una nueva y quedarse dentro aunque se revoque la original.

---

## Webhooks gestionados solo por admins con sesión

**Decisión.** Crear, listar y borrar suscripciones, y ver las entregas, exige la sesión de un admin (`RequireAdmin()` en el grupo `/api/webhooks`). Con cualquier API key, incluso la inicial de la empresa o una de lectura y escritura, o como `member`, esas rutas responden 403.

**Por qué.** Una suscripción decide a qué URL salen los datos de los clientes. Al principio el grupo aceptaba cualquier key que no fuera de solo lectura. Así, una key filtrada de la tienda podía suscribir una URL propia a `*` y recibir el email y el nombre de cada cliente nuevo, sin que nadie lo notara en el dashboard. Es la misma razón por la que una key no puede crear otras keys. Se detectó al construir la pantalla de webhooks del dashboard.

**Costo.** Una integración ya no puede registrarse sola sus webhooks: un admin lo hace desde el dashboard una vez. Es un paso manual y poco frecuente, a cambio de que una key filtrada no exponga datos de clientes.

---

## Logs JSON con el logging de .NET, sin Serilog

**Decisión.** Los logs salen por consola con el formateador JSON que trae .NET (`Logging:Console:FormatterName = json`), una línea por evento. Los eventos propios se declaran con `[LoggerMessage]` en `ApiLog` y `AppLog`, cada uno con un `EventId` fijo. Los datos van en `State` con nombre propio (`State.AccountId`, `State.Email`), no solo en `Scopes`.

**Por qué.** En un contenedor lo estándar es escribir a stdout y que la plataforma (CloudWatch, en AWS) recoja las líneas. El formateador JSON de .NET ya hace eso, así que Serilog sería una dependencia más sin ganar nada. `[LoggerMessage]` genera el código sin reflexión y obliga a declarar cada evento en un solo lugar, que sirve de catálogo. Los datos van en `State` porque en `Scopes` la posición de cada uno dentro del arreglo depende de qué middleware abrió el scope, y una consulta no puede depender de eso. Un detalle que descubrió una prueba: con `[LoggerMessage]`, un parámetro que no aparece en el texto del mensaje no llega al JSON, así que todos aparecen en el mensaje. El log por petición tiene demasiados campos para un mensaje legible y arma su estado a mano (`RequestLogState`).

**Descartado.** Serilog con su sink de CloudWatch: ata la aplicación a AWS y duplica lo que ya hace la plataforma.

---

## El email y la IP se registran completos

**Decisión.** Los logs de login, de rechazos y de auditoría llevan el email completo y la IP del cliente. No se enmascaran ni se reemplazan por un hash.

**Por qué.** Sin ellos no se puede responder a lo que de verdad se pregunta: "¿desde dónde se intentó entrar a la cuenta de Ana?", "¿qué IP probó 300 emails?", "Luis dice que no puede entrar: ¿qué pasó?". Un email enmascarado (`a***@tienda.com`) no distingue a dos personas, y un hash obliga a calcularlo para cada búsqueda. Los secretos (contraseñas, keys, tokens) nunca se registran, y hay pruebas que lo comprueban.

**Costo.** Son datos personales: el log group debe tener una retención limitada y acceso restringido (ver [observabilidad](observabilidad.md#en-aws-con-cloudwatch)).

---

## La última IP en `users` y `api_keys`, no en `customers`

**Decisión.** `users.last_login_ip` y `api_keys.last_used_ip` (`inet`), al lado de `last_login_at` y `last_used_at`. Salen en `GET /api/users` y `GET /api/api-keys`.

**Por qué.** Las IPs que llegan a la API son de quien llama: una persona con sesión o una integración con su key. Los clientes de cada empresa nunca llaman a la API (lo hace la tienda en su nombre), así que una IP en `customers` sería la del servidor de la tienda y no diría nada del cliente. Guardar solo la última IP le da al admin una señal útil en el dashboard ("esta key se usó desde una IP que no es la de la tienda") sin una tabla que crezca con cada petición; el historial completo está en los logs. `inet` y no texto: Postgres valida el formato, acepta IPv4 e IPv6 y permite buscar por red (`<<= '10.0.0.0/8'`).

**Descartado.** Una tabla de historial de accesos: crecería con cada petición y repetiría lo que ya está en los logs.

---

## X-Forwarded-For solo desde proxies de confianza

**Decisión.** `UseForwardedHeaders` reemplaza la IP de la conexión por la de `X-Forwarded-For` solo si la petición llega desde el loopback o desde una IP o red de `ForwardedHeaders:KnownProxies` / `KnownNetworks`, y solo toma el último salto.

**Por qué.** Cualquier cliente puede mandar `X-Forwarded-For: 1.2.3.4`. Si se le creyera siempre, un atacante elegiría la IP que queda en los logs y en `last_login_ip`, y un futuro límite de intentos por IP se saltaría cambiando el encabezado. Detrás de un balanceador hay que configurar su red; si no, todas las IPs registradas serían la del balanceador, lo cual se nota enseguida y es mucho menos grave que confiar en cualquiera.

---

## OpenTelemetry solo cuando hay a dónde enviarlo

**Decisión.** Trazas, métricas y logs por OTLP se registran solo si existe `OTEL_EXPORTER_OTLP_ENDPOINT`. Sin la variable, la API no carga listeners ni exportadores.

**Por qué.** OpenTelemetry es el estándar: el mismo código envía a un Aspire Dashboard en local, a un ADOT Collector que reparte a CloudWatch y X-Ray en AWS, o a cualquier otro proveedor, sin tocar la aplicación. Encenderlo sin destino solo gastaría CPU en armar trazas que nadie recibe y llenaría la consola de errores de conexión. Las variables son las estándar (`OTEL_*`), así que quien opere la API no necesita leer el código para configurarla.

---

## Métricas sin AccountId

**Decisión.** Las métricas propias (`crm.auth.logins`, `crm.auth.rejections`, `crm.webhooks.deliveries`, `crm.ratelimit.rejections`) solo llevan etiquetas de un conjunto fijo (resultado, motivo). La empresa va en los logs y en las trazas (`crm.account_id`), nunca en una métrica.

**Por qué.** Cada combinación distinta de etiquetas es una serie nueva, y en CloudWatch se paga por serie. Con `AccountId` como etiqueta, el costo crecería con cada empresa nueva. Las alarmas responden "¿hay un problema?" y para eso basta el total; "¿a quién le pasa?" se responde después en los logs.

---

## Filtros de órdenes por datos del cliente con una subconsulta

**Decisión.** `GET /api/orders` filtra por nombre, apellido, email y teléfono del cliente con una sola subconsulta (`customer_id IN (SELECT id FROM customers WHERE ...)`), armada con especificaciones de `Customer` combinadas. El nombre y el email del cliente se agregan a cada orden del listado con una consulta por página, sin copiarlos a `orders`.

**Por qué.** `Order` y `Customer` son aggregates distintos: la orden solo guarda `CustomerId`, sin navegación. La subconsulta respeta eso y reutiliza el patrón Specification del listado de clientes. Juntar todos los filtros del cliente en una especificación produce una sola subconsulta y no una por campo. Copiar el email y el nombre a `orders` evitaría el cruce, pero dejaría dos copias que se desincronizan cuando el cliente cambia sus datos.

**Órdenes de clientes borrados.** Se incluyen. La subconsulta apaga solo el filtro con nombre `SoftDelete` (EF Core 10 permite ignorar un filtro concreto) y mantiene el de empresa. Cada orden dice `customerDeleted` para que el dashboard lo muestre.

---

## Health checks separados: live y ready

**Decisión.** `/health/live` solo dice que el proceso responde; `/health/ready` además revisa Postgres con un límite de 3 segundos. `/health` se conserva igual que antes.

**Por qué.** Son dos preguntas con respuestas distintas. Si Postgres cae, la instancia no puede atender (ready falla y el balanceador deja de mandarle tráfico), pero reiniciarla no arregla nada, así que live sigue en 200 y el orquestador no la reinicia en bucle. Se exponen con `MapGet` en lugar de `MapHealthChecks` para que salgan documentadas en Swagger como el resto. No devuelven detalles del error: el motivo va al log.

---

## Límite de peticiones en la API, por credencial, y en memoria

**Decisión.** El límite lo pone la propia API con el middleware de ASP.NET Core: uno por API key y uno por usuario con sesión en `/api`, y uno por IP solo en las rutas sin credencial (login, aceptar invitación, alta de empresas). Ventana fija de un minuto, sin cola, con los contadores en la memoria de cada instancia. Delante, al desplegar, AWS WAF con reglas por IP.

**Por qué.** El WAF solo ve IPs y no sabe de qué empresa es una petición, así que no puede evitar que una empresa sature la API para las demás: eso solo lo sabe la API después de leer la key. Por eso hay dos capas: el WAF frena las inundaciones baratas antes de que lleguen, y la API reparte la capacidad entre empresas. En `/api` se cuenta por credencial y no por IP porque toda una oficina puede salir por la misma IP. Cada key tiene su propio contador y no uno por empresa: así una integración en bucle no deja sin servicio al resto de integraciones de su empresa, ni al dashboard. En las rutas anónimas no hay credencial, así que la IP es lo único con qué contar, y el límite cubre lo que el bloqueo por email no ve: una contraseña probada contra muchos emails.

**Descartado por ahora.** Redis para compartir los contadores entre instancias: con una o dos instancias, que una key llegue al doble del límite no es un problema, y Redis añade un servicio más que operar y una dependencia en cada petición. Se añade cuando haya varias instancias y el límite tenga que ser exacto. Ventana deslizante o token bucket: suavizan los picos en el borde del minuto, pero la ventana fija es la más fácil de explicar a quien integra ("600 por minuto") y basta para el objetivo.

---

## Cabeceras de seguridad: solo las que tienen efecto en una API

**Decisión.** La API envía `Cache-Control: no-store`, `X-Content-Type-Options: nosniff`, `Cross-Origin-Resource-Policy: same-origin` y HSTS (configurable, 1 día y sin subdominios por defecto, sin preload, solo fuera de Desarrollo), y apaga la cabecera `Server`. No envía CSP, `X-Frame-Options` ni `Referrer-Policy`.

**Por qué.** Cada cabecera se eligió por el ataque que frena en esta API concreta: JSON servido en el mismo dominio que el dashboard, con cookie `Secure` y `SameSite=Strict`, y el token de invitación en el `#` de la URL, que el navegador nunca envía. `no-store` es la que más aporta: las respuestas traen datos personales y, sin ella, CloudFront puede guardarlas con su caché por defecto. CSP, `frame-ancestors` y `Referrer-Policy` solo actúan cuando la respuesta se muestra como página, y un JSON no se muestra así: ponerlas daría una falsa sensación de seguridad y sumaría reglas que nadie sabe para qué están. Su lugar es el front, que sí es una página.

**HSTS corto al principio.** Un año es lo habitual, pero mientras dura el navegador no deja entrar si el certificado falla, ni siquiera con el botón de "continuar", y `includeSubDomains` rompe cualquier subdominio que solo tenga HTTP. En un despliegue nuevo, sin el dominio ni el certificado probados, ese riesgo no compensa: se empieza con 1 día, sin subdominios, y se sube a 365 cambiando `Hsts:MaxAgeDays`, sin tocar código. Si hay que echarse atrás, `0` hace que cada navegador olvide la regla en su siguiente visita.

**HSTS sin preload.** Entrar en la lista de precarga de los navegadores es casi irreversible y obliga a que todos los subdominios tengan HTTPS para siempre. Se decide cuando exista el dominio definitivo. Si un 500 sale sin HSTS no pasa nada: el navegador la recuerda de cualquier respuesta anterior.

---

## Bloqueo de SSRF al conectar, no antes de enviar

**Decisión.** El envío de webhooks resuelve el DNS dentro del `ConnectCallback` del `SocketsHttpHandler`, rechaza el host si alguna de sus IPs es interna (loopback, privada, link-local, CGNAT, multicast, reservada, también en IPv6 y en IPv6 que esconden una IPv4) y conecta a esas mismas IPs. No sigue redirecciones ni usa proxy. La política (`WebhookEgressPolicy`) no tiene ninguna clave de configuración.

**Por qué.** La URL de una suscripción la escribe una empresa. Sin el bloqueo, `https://169.254.169.254/...` haría que el CRM pidiera a la metadata de la nube sus credenciales temporales, y la respuesta quedaría guardada en la entrega, visible en el dashboard. Validar la URL antes de enviar no basta: el DNS podría responder una IP pública a la validación y una interna a la conexión (*DNS rebinding*), y una redirección llevaría a otra IP después de validar. Validar en el momento de conectar y conectar a lo validado cierra los dos huecos. Sin configuración, nadie puede apagar el bloqueo por error en un despliegue: las pruebas usan un permiso de loopback que solo existe dentro del código (`ForLocalTests`, `internal`).

**Costo.** Un receptor en la red privada (por ejemplo, la tienda en la misma VPC) no puede recibir webhooks: tiene que exponer una URL HTTPS pública.

---

## Reclamar y entregar por separado, con la reserva en la base

**Decisión.** El despachador se divide en dos casos de uso: `WebhookClaimer` reserva las entregas que tocan (columna `locked_until`, en una sola sentencia con `FOR UPDATE SKIP LOCKED`) y pasa sus ids a `IWebhookQueue`; `WebhookDeliverer` hace un intento por id y descarta sin enviar la entrega que ya no toca. Los reintentos los decide la base (`next_retry_at`), no la cola.

**Por qué.** Reservar en una sola sentencia evita mantener una transacción abierta mientras se espera a un receptor, que puede tardar hasta el tiempo límite; si el proceso muere, la reserva vence y otro retoma la entrega. Separar los dos pasos permite que `WebhookClaimer` publique solo los ids en AWS SQS (`SqsWebhookQueue`) y que `WebhookDeliverer` los entregue desde `Crm.Lambda.WebhookDeliver` (o en pruebas con un doble de `IWebhookQueue`), sin tocar las reglas. Que la base mande en los reintentos evita sumar dos mecanismos: SQS solo puede retrasar un mensaje 15 minutos, y las esperas llegan a 12 horas.

**Costo.** La entrega es "al menos una vez": si el proceso se cae entre el envío y el guardado, el receptor recibe el aviso de nuevo. Se mitiga con el `id` del evento en el cuerpo y en `X-Webhook-Id`, y con `xmin` como token de concurrencia para que dos procesos no pisen el resultado del otro.

