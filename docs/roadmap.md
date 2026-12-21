# Roadmap

Lo que falta para pasar de portafolio a producción, en el orden en que lo haría. Cada punto dice por qué va en ese lugar.

## 1. Envío real de webhooks ✅

Hecho: `HttpWebhookSender` con solo HTTPS, bloqueo de SSRF al conectar (se valida y se conecta a la misma IP), sin redirecciones y con tiempo límite; entregas reservadas con `locked_until` y `FOR UPDATE SKIP LOCKED`; reclamar y entregar separados detrás de `IWebhookQueue`; `Crm.Api` en Lambda (`AddAWSLambdaHosting`), `OriginVerify`, `ForwardedHeaders` para CloudFront, lectura de Parameter Store / Secrets Manager (`AddAwsConfiguration`), `SqsWebhookQueue` y los proyectos `Crm.Lambda.WebhookClaim` y `Crm.Lambda.WebhookDeliver` (ver [webhooks](api/webhooks.md#cómo-se-envía) y [decisiones](decisiones.md#bloqueo-de-ssrf-al-conectar-no-antes-de-enviar)).

Pendiente: la infraestructura en Terraform (`infra-crm`) y los pipelines de CI; un reenvío manual de entregas `failed` desde el dashboard. En local, las pruebas reales de AWS se ejecutan con el emulador oficial `aws-emulator` (no LocalStack).

## 2. Gestión de API keys ✅

Hecho: varias keys por empresa, con nombre y opción de solo lectura; crear, listar y revocar desde la sesión de un admin (ver [cuentas](api/cuentas.md#api-keys)).

Pendiente: permisos por área (solo clientes, solo órdenes) si alguna integración los necesita.

## 3. Cambios de esquema versionados ✅

Hecho: el esquema pasó de `db/crm.sql` a migraciones de EF Core, que se aplican al desplegar con un `migrations bundle` y un usuario de base propio (ver [arquitectura](arquitectura.md#al-desplegar) y [decisiones](decisiones.md#el-esquema-en-migraciones-de-ef-core)).

Pendiente: el paso del bundle en el pipeline de despliegue, cuando exista el pipeline.

## 4. Usuarios del equipo (en parte ✅)

Hecho: login con email y contraseña, sesión por cookie, roles `admin` y `member`, invitaciones de un solo uso y restablecer acceso desde un admin (ver [usuarios y sesión](api/usuarios-y-sesion.md)).

Pendiente:
- `author` en las notas y `assignedTo` en las tareas pasan a ser el usuario autenticado en lugar de texto libre.
- Envío de invitaciones y "olvidé mi contraseña" por correo (por ejemplo con SES).
- Segundo factor (TOTP) para los admins.
- Límite de intentos por IP en `/auth/login` (hoy el límite es por email: frena a quien ataca una cuenta, no a quien prueba muchos emails desde la misma IP). `UseForwardedHeaders` ya está, y los logins fallidos ya quedan registrados con su IP (ver [observabilidad](observabilidad.md)): falta el límite en sí.

## 5. Operación

- **Cabeceras de seguridad ✅** En la API: `Cache-Control: no-store`, `nosniff`, `Cross-Origin-Resource-Policy`, HSTS y sin cabecera `Server` ([arquitectura](arquitectura.md#cabeceras-de-seguridad)). Falta al desplegar: subir `Hsts:MaxAgeDays` a 365 cuando el HTTPS del dominio esté probado, y una *response headers policy* en CloudFront para el front, con CSP, `frame-ancestors 'none'` (el dashboard sí tiene botones que enmarcar), `Referrer-Policy`, `Permissions-Policy` y HSTS en el dominio del dashboard.
- **Rate limiting ✅** Límite por API key, por sesión y por IP en las rutas sin credencial, con el middleware integrado de ASP.NET Core ([arquitectura](arquitectura.md#límite-de-peticiones)). Falta al desplegar: reglas por IP en AWS WAF delante del balanceador, y mover los contadores a Redis (ElastiCache) si hay varias instancias y el límite debe ser exacto. Más adelante, límites distintos por empresa si hay planes.
- **Observabilidad ✅** Logs JSON, eventos de seguridad y auditoría, `traceId` en cada respuesta, OpenTelemetry (trazas, métricas, logs), health checks `live`/`ready` y última IP de usuarios y keys ([observabilidad](observabilidad.md)). Falta: una métrica de entregas de webhook pendientes (un gauge que consulte la base) y desplegar el ADOT Collector y las alarmas cuando exista la infraestructura en AWS.
- **Limpieza del outbox:** archivar o borrar entregas `delivered` viejas para que la tabla no crezca sin fin.
- **CI:** compilar, probar (Testcontainers funciona en GitHub Actions) y revisar dependencias en cada push.

## 6. Rendimiento, cuando haga falta medirlo

- Columna `total_spent` mantenida al registrar órdenes, si el filtro `minSpent` se vuelve lento con muchos clientes (ver [decisiones](decisiones.md)).
- Paginación por cursor en la línea de tiempo, si algún cliente acumula miles de eventos.
- Índices trigram (`pg_trgm`) en nombre, apellido y teléfono de `customers`, si las búsquedas parciales de órdenes y clientes se vuelven lentas con muchos clientes por empresa.
- Columnas `last_order_at` y `total_spent` en `customers`, mantenidas al registrar y cambiar órdenes, si los filtros por última compra y por gasto (hoy subconsultas por cliente) se vuelven lentos con muchas órdenes por empresa.
- Filtros de órdenes que necesitan datos nuevos de la tienda: IP del comprador, código de descuento, campaña y SKU de los ítems.
- Actualizar `last_used_at` de las API keys como máximo una vez por minuto, para no escribir en cada petición.

## 7. Funcionalidad

- **Segmentos guardados:** guardar una combinación de filtros con nombre ("vip de Instagram con más de 500.000 gastados").
- **La tienda en línea:** es la fase siguiente del proyecto. El CRM ya expone lo que necesita (clientes y órdenes por API) y no hay que cambiarlo para que exista.
