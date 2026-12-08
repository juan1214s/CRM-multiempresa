# CRM multiempresa

Guía completa del proyecto (fuente de verdad): https://claude.ai/artifact/N8CYuHPixrbFVpgiyfZfDp
Se construye un paso a la vez según la sección 6 de la guía; no avanzar hasta que `dotnet build` y `dotnet test` pasen.

## Base de datos de desarrollo
- En esta máquina se usa el Postgres 16 ya existente (contenedor `mi-postgres-local`, puerto 5432), base `crm`.
  La cadena está en `dotnet user-secrets` del proyecto Crm.Api (no en el repositorio).
- `appsettings.Development.json` apunta al Postgres de `docker-compose.yml` (puerto 5433), para quien clone el repo.
- Reaplicar el esquema desde cero:
  `docker exec mi-postgres-local psql -U admin -d postgres -c "DROP DATABASE crm" -c "CREATE DATABASE crm"`
  `docker exec -i mi-postgres-local psql -U admin -d crm -v ON_ERROR_STOP=1 < db/crm.sql`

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
