# Decisiones de diseño

Registro de las decisiones que no son obvias leyendo el código: qué elegí, qué descarté y por qué.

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
