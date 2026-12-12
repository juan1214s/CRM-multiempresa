# Cuentas

Una cuenta es una empresa que usa el CRM. Cada empresa tiene sus API keys (para integraciones) y sus usuarios (personas que entran con contraseña, ver [usuarios y sesión](usuarios-y-sesion.md)). Todo lo que hace en `/api` queda limitado a sus propios datos. Cada API key y cada sesión tienen un límite de peticiones por minuto: al superarlo, cualquier ruta responde 429 con el encabezado `Retry-After` (ver [límite de peticiones](../arquitectura.md#límite-de-peticiones)).

---

## POST /admin/accounts

### Para qué sirve
Da de alta una empresa, le genera su primera API key y crea su primer usuario administrador.

### Autenticación
Encabezado `X-Admin-Key` con la clave de administración (`Admin:Key` en la configuración). No usa API key de empresa, porque la empresa todavía no existe.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `name` | string | sí | 1 a 200 caracteres. Se quitan los espacios de los lados. |
| `currency` | string | no | Código ISO 4217 de 3 letras. Se pasa a mayúsculas. Si no se envía, vale `USD`. |
| `ownerEmail` | string | sí | Email del primer administrador. Formato `algo@dominio.tld`, máximo 320 caracteres. Único en todo el sistema. |

### Respuesta de éxito: 201 Created

Encabezado `Location: /api/me`.

```json
{
  "accountId": 1,
  "name": "Tienda Aurora",
  "currency": "COP",
  "apiKey": "crm_NokvYi41chZxaVxmCmkdlJmhlguptGT2r8hQlR6AEfY",
  "ownerInvitation": {
    "userId": 1,
    "email": "dueno@tienda.com",
    "token": "inv_3q2-7wEAAAAk0Qx9b1sVZbq3Yw4lWm3hLx2c9u0aBcd",
    "expiresAt": "2026-12-09T15:00:00+00:00"
  }
}
```

La key se llama "Clave inicial". El token se le entrega al administrador para que fije su contraseña en `POST /auth/accept-invitation`.

### Errores

| Código | Cuándo |
|---|---|
| 400 | `name` vacío o de más de 200 caracteres, `currency` que no son 3 letras, `ownerEmail` vacío o mal formado, o JSON mal formado. |
| 401 | Falta `X-Admin-Key` o no coincide con la configurada. |
| 409 | Ya existe un usuario con `ownerEmail`. No se crea nada. |
| 429 | La IP superó su límite de peticiones a las rutas sin credencial (`RateLimiting:AnonymousIp`, 10 por minuto por defecto). El encabezado `Retry-After` dice en cuántos segundos se puede reintentar. |
| 503 | El servidor no tiene `Admin:Key` configurada (es el valor por defecto en `appsettings.json`). |

Todos los errores tienen el cuerpo `{ "title": "...", "status": 400, "traceId": "..." }`.

### Eventos que levanta
Ninguno. La línea de tiempo y los webhooks son de clientes; el alta de una empresa no le pertenece a ningún cliente ni a ninguna suscripción, porque la empresa aún no tiene suscripciones.

### Ejemplo

```bash
curl -i -X POST http://localhost:5207/admin/accounts \
  -H "X-Admin-Key: dev-admin-key-solo-local" \
  -H "Content-Type: application/json" \
  -d '{"name": "Tienda Aurora", "currency": "COP", "ownerEmail": "dueno@tienda.com"}'
```

### Por qué es así
- **La key en claro solo aparece una vez.** En la base guardo su hash SHA-256 y un prefijo de 12 caracteres (`crm_NokvYi41`). Si alguien roba una copia de la base, los hashes no le sirven para entrar, y el prefijo basta para reconocer la key en un listado sin revelarla. Si la empresa la pierde, se le genera otra: no hay forma de recuperarla, y es a propósito.
- **SHA-256 y no bcrypt.** Para contraseñas usaría un hash lento con sal, porque las personas eligen contraseñas adivinables. Esta key tiene 256 bits aleatorios, así que no hay diccionario que probar, y un hash rápido me permite validarla en cada petición sin penalizar la latencia.
- **La clave de admin se compara en tiempo constante.** Comparo los SHA-256 de ambas claves con `CryptographicOperations.FixedTimeEquals`. Una comparación normal se detiene en el primer carácter distinto, y midiendo tiempos se podría adivinar la clave carácter por carácter. Comparar hashes de 32 bytes además oculta la longitud.
- **503 y no 401 cuando falta la configuración.** Decidí que `appsettings.json` lleve la clave vacía para que nunca llegue a producción una clave por defecto. Si está vacía, el endpoint queda apagado. Responder 503 deja claro que es un problema del servidor y no de quien llama.
- **Cuenta, key y admin se guardan juntos.** Van en un solo `SaveChanges`, así que no puede quedar una empresa sin key, sin admin, ni una key huérfana.
- **Toda empresa nace con un admin.** Sin él nadie podría crear más keys ni invitar a su equipo. La clave inicial se mantiene para que una integración pueda conectarse desde el primer minuto.

---

## GET /api/me

### Para qué sirve
Devuelve la empresa dueña de la API key o de la sesión con la que se llama. Con sesión, incluye también el usuario.

### Autenticación
Encabezado `X-Api-Key` con la key de la empresa, o la cookie de sesión.

### Petición
No tiene cuerpo ni parámetros.

### Respuesta de éxito: 200 OK

```json
{
  "accountId": 1,
  "name": "Tienda Aurora",
  "currency": "COP",
  "user": null
}
```

Con sesión, `user` trae `{ "id": 3, "email": "ana@tienda.com", "role": "admin" }`.

### Errores

| Código | Cuándo |
|---|---|
| 401 | No hay key ni sesión, la key no existe o está revocada, o la sesión ya no es válida. |

### Eventos que levanta
Ninguno. Lo único que cambia es `last_used_at` de la key, que no es un hecho de negocio.

### Ejemplo

```bash
curl -i http://localhost:5207/api/me \
  -H "X-Api-Key: crm_NokvYi41chZxaVxmCmkdlJmhlguptGT2r8hQlR6AEfY"
```

### Por qué es así
- **La empresa sale de la key, nunca de la petición.** Ninguna ruta de `/api` recibe un `account_id`. Si lo recibiera, bastaría con cambiar un número para leer datos de otra empresa. Al deducirlo de la key, la única forma de actuar como otra empresa es tener su key.
- **Un solo 401 para todo.** No distingo entre "no enviaste key", "no existe" y "está revocada". Así, quien prueba keys al azar no aprende nada de las respuestas.
- **Para qué existe esta ruta.** Le sirve a la tienda para comprobar, al configurarse, que su key funciona y que pertenece a la empresa correcta, antes de empezar a enviar órdenes.
- **Registro de uso.** Cada petición válida actualiza `last_used_at`. Sirve para detectar keys abandonadas antes de revocarlas. El costo es una escritura por petición; si eso pesara, lo cambiaría por una actualización como máximo una vez por minuto.

---

## API keys

Una empresa puede tener varias keys activas, una por integración. Así se revoca solo la de la integración que deja de usarse o se filtra, y se puede rotar una key sin cortar el servicio: se crea la nueva, se configura y después se revoca la vieja.

Las tres rutas exigen **sesión de un admin**. Con API key responden 403: una key filtrada no debe servir para fabricarse otra y quedarse dentro.

### POST /api/api-keys

Crea una key.

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `name` | string | sí | Para qué se usa. 1 a 100 caracteres. Ejemplo: "Tienda en línea". |
| `readOnly` | boolean | no | Si es `true`, la key solo permite `GET`. Por defecto `false`. |

Respuesta **201 Created**:

```json
{ "id": 4, "name": "Reportes", "prefix": "crm_Q2xhdmVT", "readOnly": true,
  "apiKey": "crm_Q2xhdmVTZWNyZXRh...", "createdAt": "2026-12-06T15:20:00+00:00" }
```

La key en claro solo aparece en esta respuesta.

### GET /api/api-keys

Lista las keys de la empresa, activas primero. Nunca incluye la key ni su hash.

```json
[
  { "id": 4, "name": "Reportes", "prefix": "crm_Q2xhdmVT", "readOnly": true, "revoked": false,
    "lastUsedAt": null, "lastUsedIp": null, "createdByUserId": 3, "createdAt": "2026-12-06T15:20:00+00:00" },
  { "id": 1, "name": "Clave inicial", "prefix": "crm_NokvYi41", "readOnly": false, "revoked": false,
    "lastUsedAt": "2026-12-06T15:01:00+00:00", "lastUsedIp": "203.0.113.5", "createdByUserId": null, "createdAt": "2026-12-06T14:55:00+00:00" }
]
```

`lastUsedAt` y `lastUsedIp` dicen cuándo y desde qué IP se usó la key por última vez (IPv4 o IPv6). Si una key de la tienda aparece usada desde una IP que no es la de la tienda, probablemente se filtró y conviene revocarla. El historial completo de usos está en los logs ([observabilidad](../observabilidad.md)).

### DELETE /api/api-keys/{id}

Revoca una key. Desde la siguiente petición responde 401. Revocar dos veces responde 204.

### Errores

| Código | Cuándo |
|---|---|
| 400 | `name` vacío o de más de 100 caracteres. |
| 401 | Sin sesión ni API key. |
| 403 | Llamada con API key, o el usuario es `member`. |
| 404 | La key no existe o es de otra empresa (solo en `DELETE`). |

### Ejemplo

```bash
curl -s -b cookies.txt -X POST http://localhost:5207/api/api-keys \
  -H "Content-Type: application/json" -d '{"name": "Reportes", "readOnly": true}'
```

### Por qué es así
- **La key ya dice de qué empresa es.** Una key de "Credique" solo ve los clientes de Credique por el filtro global, sin guardar nada más. El nombre sirve para saber qué integración la usa.
- **Solo lectura con un solo `if`.** El middleware rechaza con 403 todo lo que no sea `GET` o `HEAD` si la key es de solo lectura. Una ruta nueva queda protegida sin que nadie tenga que acordarse.
- **Revocar y no borrar.** La fila conserva cuándo se usó por última vez y quién la creó.
- **Permisos por área (solo clientes, solo órdenes) quedan para después.** Solo lectura cubre el caso más común, un reporte o un tablero externo, sin tocar cada endpoint.
