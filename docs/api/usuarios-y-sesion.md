# Usuarios y sesión

Las personas de cada empresa entran al CRM con email y contraseña. Las integraciones (la tienda, un ERP) siguen usando API keys. Las dos credenciales abren las mismas rutas de `/api` y ven solo los datos de su empresa. Cada API key y cada sesión tienen un límite de peticiones por minuto: al superarlo, cualquier ruta responde 429 con el encabezado `Retry-After` (ver [límite de peticiones](../arquitectura.md#límite-de-peticiones)). El login y aceptar invitación, que se usan sin credencial, tienen en cambio un límite por IP.

| Quién | Credencial | Para qué |
|---|---|---|
| Una persona en el dashboard | Cookie `crm_session` (tras `/auth/login`) | Usar el CRM. Si es **admin**, además gestionar usuarios, API keys y webhooks. |
| Una integración | `X-Api-Key` | Usar el CRM. Nunca puede gestionar usuarios, keys ni webhooks. |

Roles:
- **`admin`**: usa el CRM y gestiona usuarios, API keys y webhooks de su empresa. El primer usuario de cada empresa es admin.
- **`member`**: usa el CRM (clientes, tareas, órdenes…), pero no gestiona accesos ni a dónde salen los datos.

Cómo entra una persona nueva:
1. Un admin la invita (`POST /api/users`) y recibe un token de un solo uso, válido 72 horas.
2. El admin le entrega el token: no se envía ningún correo.
3. La persona lo usa en `POST /auth/accept-invitation`, fija su contraseña y queda con la sesión abierta.

El primer admin de cada empresa recibe su token en la respuesta de `POST /admin/accounts` (ver [cuentas](cuentas.md)).

Los errores tienen el cuerpo `{ "title": "...", "status": 400, "traceId": "..." }`. Ninguna de estas rutas levanta eventos: la línea de tiempo y los webhooks son de clientes.

---

## POST /auth/login

### Para qué sirve
Inicia sesión con email y contraseña.

### Autenticación
Ninguna: es la ruta que la crea.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `email` | string | sí | Formato de email. No distingue mayúsculas ni espacios a los lados. |
| `password` | string | sí | No vacía, máximo 128 caracteres. |

### Respuesta de éxito: 200 OK

Deja la cookie `crm_session` (HttpOnly, SameSite=Strict, Secure fuera de Desarrollo, 8 horas que se renuevan con el uso).

```json
{
  "accountId": 1,
  "name": "Tienda Aurora",
  "currency": "COP",
  "user": { "id": 3, "email": "ana@tienda.com", "role": "admin" }
}
```

### Errores

| Código | Cuándo |
|---|---|
| 400 | Falta el email o no tiene formato válido, o la contraseña está vacía o supera 128 caracteres. No cuenta como intento. |
| 401 | Email desconocido, contraseña incorrecta, usuario desactivado o invitación sin aceptar. Siempre el mismo mensaje. |
| 429 | El email agotó sus intentos (tenga cuenta o no), o la IP superó su límite de peticiones (`RateLimiting:AnonymousIp`, 10 por minuto por defecto) con cualquier email. En los dos casos el encabezado `Retry-After` dice en cuántos segundos se puede reintentar. |

### Ejemplo

```bash
curl -i -c cookies.txt -X POST http://localhost:5207/auth/login \
  -H "Content-Type: application/json" \
  -d '{"email": "ana@tienda.com", "password": "una frase larga y fácil de recordar"}'
```

### Por qué es así
- **Un solo 401 para todo.** Si la respuesta dijera "ese email no existe", serviría para averiguar quién tiene cuenta. Cuando el email no existe, igual se verifica la contraseña contra un hash de relleno, para que la respuesta tarde lo mismo.
- **400 para peticiones mal formadas.** Un email sin formato o una contraseña vacía no dicen nada de la base, así que se pueden explicar. Tampoco cuentan como intento.
- **Bloqueo de 15 minutos tras 5 intentos sin éxito, por email y no por usuario.** Frena a quien prueba contraseñas contra un email concreto. Se aplica igual a emails sin cuenta: si solo se bloquearan los que existen, provocar el 429 serviría para averiguar quién tiene cuenta. Mientras dura, ni la contraseña correcta entra, y los intentos no alargan el bloqueo (si no, bastaría un intento cada pocos minutos para dejar fuera a alguien para siempre). Un login correcto, aceptar una invitación o que un admin restablezca el acceso borran el contador.
- **Además, un límite por IP.** El bloqueo por email no frena a quien prueba una contraseña común contra mil emails distintos (*password spraying*): cada email recibe un solo intento. El límite por IP sí, porque cuenta todas las peticiones de esa IP sin importar el email. No reemplaza al bloqueo por email: un atacante con muchas IPs sigue chocando con él.
- **El intento se cuenta antes de verificar la contraseña**, en un solo `INSERT ... ON CONFLICT` atómico (tabla `login_attempts`). Si se contara después, cien peticiones simultáneas leerían "0 intentos" a la vez y verificarían cien contraseñas. Así, como mucho 5 llegan a verificarse.
- **Cookie y no un token en el navegador.** Un token guardado en `localStorage` lo puede leer cualquier script de la página; una cookie HttpOnly no. `SameSite=Strict` hace que el navegador no la envíe en peticiones que nacen en otro sitio, lo que frena CSRF. Ver [decisiones](../decisiones.md).

---

## POST /auth/logout

### Para qué sirve
Cierra la sesión de este navegador.

### Autenticación
Ninguna. Si no había sesión, responde igual.

### Respuesta de éxito: 204 No Content
Borra la cookie.

### Ejemplo

```bash
curl -i -b cookies.txt -X POST http://localhost:5207/auth/logout
```

### Por qué es así
- **Solo cierra este navegador.** Para cerrar todas las sesiones de una persona hay que cambiar su contraseña, su rol o desactivarla: todo eso sube su `session_version` y las demás cookies dejan de valer.

---

## POST /auth/accept-invitation

### Para qué sirve
Acepta una invitación, fija la contraseña e inicia sesión.

### Autenticación
El token de la invitación, en el cuerpo.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `token` | string | sí | El recibido en la invitación (`inv_...`). Un solo uso, 72 horas. |
| `password` | string | sí | 12 a 128 caracteres. Sin reglas de mayúsculas ni símbolos. |

### Respuesta de éxito: 200 OK
Igual que `POST /auth/login`, con la cookie de sesión.

### Errores

| Código | Cuándo |
|---|---|
| 400 | Token desconocido, ya usado o vencido; usuario desactivado; contraseña fuera de límites. |
| 429 | La IP superó su límite de peticiones, el mismo del login. El encabezado `Retry-After` dice en cuántos segundos se puede reintentar. |

### Ejemplo

```bash
curl -i -c cookies.txt -X POST http://localhost:5207/auth/accept-invitation \
  -H "Content-Type: application/json" \
  -d '{"token": "inv_...", "password": "una frase larga y fácil de recordar"}'
```

### Por qué es así
- **En la base solo está el SHA-256 del token.** Es azar de 256 bits, como una API key, así que un hash rápido basta. Quien robe la base no puede usar invitaciones pendientes.
- **Solo longitud mínima.** Las reglas de composición ("una mayúscula y un símbolo") empujan a contraseñas como `Clave2026!`. Pedir 12 caracteres favorece frases largas, que es lo que recomienda NIST 800-63B.
- **La contraseña se valida antes de buscar el token.** Si la contraseña es corta, el token sigue sirviendo para el siguiente intento.
- **Borra los intentos fallidos de login del email.** Una contraseña recién fijada empieza sin intentos acumulados. Esta ruta no tiene el límite de intentos del login: el token ya es secreto de 256 bits.

---

## POST /api/me/password

### Para qué sirve
Cambia la contraseña del usuario de la sesión.

### Autenticación
Sesión. Con API key responde 403: una key no tiene contraseña.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `currentPassword` | string | sí | La contraseña actual. |
| `newPassword` | string | sí | 12 a 128 caracteres. |

### Respuesta de éxito: 204 No Content
Renueva la cookie de esta sesión.

### Errores

| Código | Cuándo |
|---|---|
| 400 | Contraseña actual incorrecta o nueva fuera de límites. |
| 401 | Sin sesión. |
| 403 | Llamada con API key. |

### Por qué es así
- **Cierra las demás sesiones.** Si alguien cambia la contraseña porque cree que se la robaron, cualquier sesión abierta con la anterior debe morir. La sesión actual se renueva con la versión nueva.
- **400 y no 401 si la contraseña actual es incorrecta.** Un 401 haría que el dashboard creyera que la sesión venció y mandara a la persona al login.

---

## GET /api/users

### Para qué sirve
Lista los usuarios de la empresa, incluidos los desactivados y los que no han aceptado su invitación.

### Autenticación
Sesión de un admin.

### Respuesta de éxito: 200 OK

```json
[
  { "id": 3, "email": "ana@tienda.com", "role": "admin", "active": true, "invitationPending": false,
    "lastLoginAt": "2026-12-06T15:02:11+00:00", "lastLoginIp": "203.0.113.5", "createdAt": "2026-12-06T14:55:00+00:00" },
  { "id": 4, "email": "luis@tienda.com", "role": "member", "active": true, "invitationPending": true,
    "lastLoginAt": null, "lastLoginIp": null, "createdAt": "2026-12-06T15:10:00+00:00" }
]
```

`lastLoginAt` y `lastLoginIp` dicen cuándo y desde qué IP entró la persona por última vez (IPv4 o IPv6); se actualizan en cada login correcto y al aceptar la invitación. Si un admin ve una IP que no reconoce, puede desactivar al usuario o pedirle que cambie la contraseña. Los intentos fallidos, con su IP, quedan en los logs ([observabilidad](../observabilidad.md)).

### Errores

| Código | Cuándo |
|---|---|
| 401 | Sin sesión ni API key. |
| 403 | Llamada con API key, o el usuario es `member`. |

---

## POST /api/users

### Para qué sirve
Da acceso a una persona y devuelve su invitación.

### Autenticación
Sesión de un admin.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `email` | string | sí | Formato `algo@dominio.tld`, máximo 320 caracteres. Único en todo el sistema. |
| `role` | string | no | `admin` o `member`. Por defecto `member`. |

### Respuesta de éxito: 201 Created

```json
{ "userId": 4, "email": "luis@tienda.com", "token": "inv_Q2xhdmVTZWNyZXRh...", "expiresAt": "2026-12-09T15:10:00+00:00" }
```

### Errores

| Código | Cuándo |
|---|---|
| 400 | Email vacío o mal formado, rol desconocido. |
| 403 | Llamada con API key, o el usuario es `member`. |
| 409 | El email ya tiene usuario, en esta o en otra empresa. |

### Por qué es así
- **El token se muestra una sola vez.** Igual que las API keys: si quedara en un listado, acabaría en capturas de pantalla.
- **Sin correo.** Enviar correos exige un proveedor (por ejemplo SES), plantillas y manejar rebotes. Por ahora el admin entrega el enlace por el canal que ya usa con su equipo.
- **Email único global.** Una persona pertenece a una sola empresa, así el login no necesita preguntar "¿a qué empresa quieres entrar?".

---

## PATCH /api/users/{id}

### Para qué sirve
Cambia el rol de un usuario, o lo desactiva y reactiva.

### Autenticación
Sesión de un admin.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `role` | string | no | `admin` o `member`. |
| `active` | boolean | no | `false` le quita el acceso; `true` se lo devuelve. |

Los campos que no se envían no cambian.

### Respuesta de éxito: 200 OK
El usuario, con el mismo formato que en `GET /api/users`.

### Errores

| Código | Cuándo |
|---|---|
| 400 | Rol desconocido. |
| 403 | Llamada con API key, o el usuario es `member`. |
| 404 | El usuario no existe o es de otra empresa. |
| 409 | El cambio dejaría a la empresa sin ningún admin activo. |

### Por qué es así
- **Efecto inmediato.** Desactivar o cambiar el rol sube `session_version`. El middleware compara esa versión con la de la cookie en cada petición, así que la persona pierde el acceso en su siguiente clic, sin esperar a que la cookie venza.
- **Desactivar y no borrar.** Las API keys que creó la persona siguen apuntando a ella, y más adelante también lo harán sus notas y tareas.
- **Siempre queda un admin.** Sin admin activo nadie podría volver a crear keys ni invitar usuarios, y habría que arreglarlo a mano en la base.

---

## POST /api/users/{id}/invitation

### Para qué sirve
Genera una invitación nueva. Sirve para reenviar una invitación vencida y para **restablecer una contraseña olvidada**.

### Autenticación
Sesión de un admin.

### Respuesta de éxito: 200 OK
Igual que `POST /api/users`.

### Errores

| Código | Cuándo |
|---|---|
| 400 | El usuario está desactivado. |
| 403 | Llamada con API key, o el usuario es `member`. |
| 404 | El usuario no existe o es de otra empresa. |

### Por qué es así
- **Anula la contraseña y cierra sus sesiones.** Si alguien la olvidó, o se sospecha que otra persona la conoce, la anterior no debe seguir sirviendo. Hasta que acepte el nuevo token, la persona no puede entrar.
- **Quita el bloqueo por intentos fallidos.** Borra la fila del email en `login_attempts`, así la persona no tiene que esperar los 15 minutos después de que el admin le restablece el acceso.
- **Lo hace un admin y no un "olvidé mi contraseña" por correo.** No hay envío de correos. Cuando lo haya, este mismo token podrá viajar en un enlace.
