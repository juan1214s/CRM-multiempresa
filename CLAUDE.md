# CRM multiempresa

Guía completa del proyecto (fuente de verdad): https://claude.ai/artifact/N8CYuHPixrbFVpgiyfZfDp
Se construye un paso a la vez según la sección 6 de la guía; no avanzar hasta que `dotnet build` y `dotnet test` pasen.

## Base de datos de desarrollo
- En esta máquina se usa el Postgres 16 ya existente (contenedor `mi-postgres-local`, puerto 5432), base `crm`.
  La cadena está en `dotnet user-secrets` del proyecto Crm.Api (no en el repositorio).
- `appsettings.Development.json` apunta al Postgres de `docker-compose.yml` (puerto 5433), para quien clone el repo.
- El esquema son las migraciones de EF Core (`src/Crm.Infrastructure/Persistence/Migrations`); ya no hay `db/crm.sql`.
  La herramienta de diseño lee la cadena de la variable `ConnectionStrings__Crm` (o `--connection`).
- Reaplicar el esquema desde cero:
  `docker exec mi-postgres-local psql -U admin -d postgres -c "DROP DATABASE crm" -c "CREATE DATABASE crm"`
  `dotnet ef database update --project src/Crm.Infrastructure --startup-project src/Crm.Infrastructure --connection "<cadena de user-secrets>"`

## Progreso
- [x] Paso 0. Base del proyecto
- [x] Paso 1. Cuentas y API keys (incluye GET /api/me para probar la key)
- [x] Paso 2. Clientes y aislamiento por cuenta (incluye GET /api/customers paginado; los filtros llegan en el paso 4)
- [x] Paso 3. Línea de tiempo
- [x] Paso 4. Tracking y búsqueda (Tag y CustomerTag ya mapeados; sus rutas son del paso 5)
- [x] Paso 5. Notas, etiquetas y bloqueo
- [x] Paso 6. Tareas
- [x] Paso 7. Órdenes y consentimiento
- [x] Paso 8. Estructura de webhooks
- [x] Paso 9. Pruebas finales y documentación
- [x] Paso 10. Usuarios por empresa (login, sesión por cookie, roles admin/member, invitaciones) y gestión de API keys
  (fuera de la guía original; rama `feature/usuarios-y-api-keys`)
- [x] Paso 11. Logs y monitoreo: logs JSON, eventos de seguridad y auditoría, traceId, OpenTelemetry, health checks
  live/ready e IP en users/api_keys (fuera de la guía original; rama `feature/logs-y-monitoreo`, ver docs/observabilidad.md)
- [x] Paso 12. Esquema con migraciones de EF Core y despliegue con `migrations bundle` (fuera de la guía original;
  rama `feature/migraciones-ef-core`, ver docs/arquitectura.md "El esquema vive en las migraciones")
- [x] Paso 13. Rate limiting: límite por API key, por sesión y por IP en login, aceptar invitación y alta de empresas
  (fuera de la guía original; rama `feature/rate-limiting`, ver docs/arquitectura.md "Límite de peticiones")
- [x] Paso 14. Cabeceras de seguridad: no-store, nosniff, CORP, HSTS y sin cabecera Server (fuera de la guía original;
  rama `feature/cabeceras-seguridad`, ver docs/arquitectura.md "Cabeceras de seguridad")
- [x] Paso 15. Envío real de webhooks: HttpWebhookSender con bloqueo de SSRF, reclamar y entregar separados con reserva
  (`locked_until`) y cola en memoria (fuera de la guía original; rama `feature/webhooks-http`, ver docs/api/webhooks.md)
