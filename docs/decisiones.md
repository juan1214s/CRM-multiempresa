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

## El esquema en SQL y no en migraciones de EF Core

**Decisión.** `db/crm.sql` es la fuente de verdad. EF Core solo mapea.

**Por qué.** Quería que la base defendiera sus propias reglas (`CHECK` de totales, índice único parcial del email, `jsonb` con índice GIN) y que el esquema se pudiera leer de una vez. Con migraciones, esas reglas quedan repartidas entre configuraciones de C# y archivos generados.

**Costo.** Los nombres en snake_case y los enums como texto se mapean a mano con convenciones en `OnModelCreating`. Cambiar el esquema en producción requeriría scripts versionados (ver [roadmap](roadmap.md)).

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
