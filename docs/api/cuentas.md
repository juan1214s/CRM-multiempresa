# Cuentas

Una cuenta es una empresa que usa el CRM. Cada empresa tiene su API key, y todo lo que hace en `/api` queda limitado a sus propios datos.

---

## POST /admin/accounts

### Para qué sirve
Da de alta una empresa y le genera su primera API key.

### Autenticación
Encabezado `X-Admin-Key` con la clave de administración (`Admin:Key` en la configuración). No usa API key de empresa, porque la empresa todavía no existe.

### Petición

| Campo | Tipo | Obligatorio | Límites |
|---|---|---|---|
| `name` | string | sí | 1 a 200 caracteres. Se quitan los espacios de los lados. |
| `currency` | string | no | Código ISO 4217 de 3 letras. Se pasa a mayúsculas. Si no se envía, vale `USD`. |

### Respuesta de éxito: 201 Created

Encabezado `Location: /api/me`.

```json
{
  "accountId": 1,
  "name": "Tienda Aurora",
  "currency": "COP",
  "apiKey": "crm_NokvYi41chZxaVxmCmkdlJmhlguptGT2r8hQlR6AEfY"
}
```

### Errores

| Código | Cuándo |
|---|---|
| 400 | `name` vacío o de más de 200 caracteres, `currency` que no son 3 letras, o JSON mal formado. |
| 401 | Falta `X-Admin-Key` o no coincide con la configurada. |
| 503 | El servidor no tiene `Admin:Key` configurada (es el valor por defecto en `appsettings.json`). |

Todos los errores tienen el cuerpo `{ "title": "...", "status": 400 }`.

### Eventos que levanta
Ninguno. La línea de tiempo y los webhooks son de clientes; el alta de una empresa no le pertenece a ningún cliente ni a ninguna suscripción, porque la empresa aún no tiene suscripciones.

### Ejemplo

```bash
curl -i -X POST http://localhost:5207/admin/accounts \
  -H "X-Admin-Key: dev-admin-key-solo-local" \
  -H "Content-Type: application/json" \
  -d '{"name": "Tienda Aurora", "currency": "COP"}'
```

### Por qué es así
- **La key en claro solo aparece una vez.** En la base guardo su hash SHA-256 y un prefijo de 12 caracteres (`crm_NokvYi41`). Si alguien roba una copia de la base, los hashes no le sirven para entrar, y el prefijo basta para reconocer la key en un listado sin revelarla. Si la empresa la pierde, se le genera otra: no hay forma de recuperarla, y es a propósito.
- **SHA-256 y no bcrypt.** Para contraseñas usaría un hash lento con sal, porque las personas eligen contraseñas adivinables. Esta key tiene 256 bits aleatorios, así que no hay diccionario que probar, y un hash rápido me permite validarla en cada petición sin penalizar la latencia.
- **La clave de admin se compara en tiempo constante.** Comparo los SHA-256 de ambas claves con `CryptographicOperations.FixedTimeEquals`. Una comparación normal se detiene en el primer carácter distinto, y midiendo tiempos se podría adivinar la clave carácter por carácter. Comparar hashes de 32 bytes además oculta la longitud.
- **503 y no 401 cuando falta la configuración.** Decidí que `appsettings.json` lleve la clave vacía para que nunca llegue a producción una clave por defecto. Si está vacía, el endpoint queda apagado. Responder 503 deja claro que es un problema del servidor y no de quien llama.
- **Cuenta y key se guardan juntas.** Van en un solo `SaveChanges`, así que no puede quedar una empresa sin key ni una key huérfana.

---

## GET /api/me

### Para qué sirve
Devuelve la empresa dueña de la API key con la que se llama.

### Autenticación
Encabezado `X-Api-Key` con la key de la empresa.

### Petición
No tiene cuerpo ni parámetros.

### Respuesta de éxito: 200 OK

```json
{
  "accountId": 1,
  "name": "Tienda Aurora",
  "currency": "COP"
}
```

### Errores

| Código | Cuándo |
|---|---|
| 401 | Falta `X-Api-Key`, la key no existe o está revocada. |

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
