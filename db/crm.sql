-- =====================================================================
-- CRM (PostgreSQL 16). Fuente de verdad del esquema: este archivo.
-- Docker lo ejecuta al crear la base (docker-entrypoint-initdb.d) y los
-- tests de integracion lo aplican a su propio contenedor.
-- =====================================================================

-- ---------- MULTI-EMPRESA ----------

CREATE TABLE accounts (
  id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  name        varchar(200) NOT NULL,
  currency    varchar(3)   NOT NULL DEFAULT 'USD',   -- una moneda por empresa: las ordenes deben usarla
  created_at  timestamptz  NOT NULL DEFAULT now()
);

-- Personas que entran con email y contraseña. Una persona pertenece a una sola empresa
-- y el email es único en todo el sistema: el login no necesita elegir empresa.
CREATE TABLE users (
  id                    bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  account_id            bigint       NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
  email                 varchar(320) NOT NULL UNIQUE,              -- en minúsculas
  password_hash         varchar(200),                              -- PBKDF2; null hasta aceptar la invitación
  role                  varchar(10)  NOT NULL CHECK (role IN ('admin','member')),
  active                boolean      NOT NULL DEFAULT true,
  invitation_token_hash varchar(64)  UNIQUE,                       -- SHA-256 hex del token de un solo uso
  invitation_expires_at timestamptz,
  last_login_at         timestamptz,
  last_login_ip         inet,                                      -- desde dónde entró la última vez
  session_version       int          NOT NULL DEFAULT 0,           -- al subir, invalida las sesiones abiertas
  created_at            timestamptz  NOT NULL DEFAULT now()
);
CREATE INDEX ix_users_account ON users(account_id);

-- Intentos de login por email, exista o no el usuario: así el bloqueo se comporta igual para
-- todos y no revela qué emails tienen cuenta. Sin FK a users a propósito.
-- Se escribe con un INSERT ... ON CONFLICT atómico que cuenta el intento antes de verificar
-- la contraseña: las peticiones simultáneas no pueden colarse antes del bloqueo.
CREATE TABLE login_attempts (
  email         varchar(320) PRIMARY KEY,                       -- en minúsculas
  attempt_count int          NOT NULL DEFAULT 0,                -- intentos sin un login correcto desde el último reinicio
  locked_until  timestamptz,
  updated_at    timestamptz  NOT NULL
);
CREATE INDEX ix_login_attempts_updated ON login_attempts(updated_at);   -- limpieza de filas viejas

CREATE TABLE api_keys (
  id                 bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  account_id         bigint       NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
  name               varchar(100) NOT NULL,                         -- para qué se usa: "Tienda en línea", "ERP"
  read_only          boolean      NOT NULL DEFAULT false,           -- solo GET
  created_by_user_id bigint       REFERENCES users(id) ON DELETE RESTRICT,  -- null en la key del alta
  key_hash           varchar(64)  NOT NULL UNIQUE,   -- SHA-256 hex (la key en claro nunca se guarda)
  prefix             varchar(16)  NOT NULL,          -- para reconocer la key en un listado
  revoked            boolean      NOT NULL DEFAULT false,
  last_used_at       timestamptz,
  last_used_ip       inet,                          -- desde dónde se usó la última vez
  created_at         timestamptz  NOT NULL DEFAULT now()
);
CREATE INDEX ix_api_keys_account ON api_keys(account_id);

-- ---------- CLIENTES ----------

CREATE TABLE customers (
  id            bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  account_id    bigint       NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
  email         varchar(320) NOT NULL,
  first_name    varchar(100),
  last_name     varchar(100),
  phone         varchar(30),
  status        varchar(20)  NOT NULL DEFAULT 'active' CHECK (status IN ('active', 'blocked')),
  tracking_json jsonb        NOT NULL DEFAULT '{}'::jsonb,   -- tracking1..tracking20 (maximo 20 claves)
  deleted_at    timestamptz,                                  -- borrado logico
  created_at    timestamptz  NOT NULL DEFAULT now(),
  marketing_consent    boolean     NOT NULL DEFAULT false,   -- acepta recibir marketing
  marketing_consent_at timestamptz,                         -- cuando cambio por ultima vez
  updated_at    timestamptz  NOT NULL DEFAULT now()
);
-- Un email por cuenta, pero solo entre clientes NO borrados (permite volver a registrarlo)
CREATE UNIQUE INDEX ux_customers_account_email ON customers(account_id, email) WHERE deleted_at IS NULL;
CREATE INDEX ix_customers_account_created ON customers(account_id, created_at DESC);
CREATE INDEX ix_customers_account_updated ON customers(account_id, updated_at DESC);   -- filtro por fecha de modificación
CREATE INDEX ix_customers_tracking ON customers USING gin (tracking_json jsonb_path_ops);

CREATE TABLE addresses (
  id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  customer_id bigint       NOT NULL REFERENCES customers(id) ON DELETE CASCADE,
  type        varchar(10)  NOT NULL CHECK (type IN ('shipping', 'billing')),
  line1       varchar(200) NOT NULL,
  line2       varchar(200),
  city        varchar(100) NOT NULL,
  state       varchar(100),
  postal_code varchar(20),
  country     varchar(2)   NOT NULL,
  is_default  boolean      NOT NULL DEFAULT false,
  created_at  timestamptz  NOT NULL DEFAULT now()
);
CREATE INDEX ix_addresses_customer ON addresses(customer_id);

-- ---------- SEGUIMIENTO ----------

CREATE TABLE customer_notes (
  id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  customer_id bigint       NOT NULL REFERENCES customers(id) ON DELETE CASCADE,
  body        text         NOT NULL,
  author      varchar(100),
  created_at  timestamptz  NOT NULL DEFAULT now()
);
CREATE INDEX ix_customer_notes_customer ON customer_notes(customer_id, created_at DESC);

CREATE TABLE tags (
  id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  account_id  bigint      NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
  name        varchar(60) NOT NULL,
  created_at  timestamptz NOT NULL DEFAULT now(),
  UNIQUE (account_id, name)
);

CREATE TABLE customer_tags (
  customer_id bigint      NOT NULL REFERENCES customers(id) ON DELETE CASCADE,
  tag_id      bigint      NOT NULL REFERENCES tags(id) ON DELETE CASCADE,
  created_at  timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (customer_id, tag_id)
);
CREATE INDEX ix_customer_tags_tag ON customer_tags(tag_id);

CREATE TABLE tasks (
  id           bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  account_id   bigint       NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
  customer_id  bigint       NOT NULL REFERENCES customers(id) ON DELETE CASCADE,
  title        varchar(300) NOT NULL,
  due_at       timestamptz,
  status       varchar(10)  NOT NULL DEFAULT 'open' CHECK (status IN ('open', 'done')),
  assigned_to  varchar(100),
  created_at   timestamptz  NOT NULL DEFAULT now(),
  completed_at timestamptz
);
CREATE INDEX ix_tasks_account_status ON tasks(account_id, status, due_at);
CREATE INDEX ix_tasks_customer ON tasks(customer_id);

-- ---------- COMPRAS (registros que llegan desde la tienda por API) ----------

CREATE TABLE orders (
  id                bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  account_id        bigint        NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
  customer_id       bigint        NOT NULL REFERENCES customers(id) ON DELETE RESTRICT,
  external_id       varchar(100)  NOT NULL,                  -- id de la orden en la tienda
  status            varchar(20)   NOT NULL DEFAULT 'pending'
                    CHECK (status IN ('pending', 'paid', 'shipped', 'delivered', 'cancelled', 'refunded')),
  currency          varchar(3)    NOT NULL,
  subtotal          numeric(12,2) NOT NULL CHECK (subtotal >= 0),
  tax               numeric(12,2) NOT NULL DEFAULT 0 CHECK (tax >= 0),
  shipping_cost     numeric(12,2) NOT NULL DEFAULT 0 CHECK (shipping_cost >= 0),
  discount_total    numeric(12,2) NOT NULL DEFAULT 0 CHECK (discount_total >= 0),
  total             numeric(12,2) NOT NULL CHECK (total >= 0),
  payment_reference varchar(100),                            -- id del pago en la pasarela (nunca datos de tarjeta)
  placed_at         timestamptz   NOT NULL,                  -- cuando se hizo la compra en la tienda
  created_at        timestamptz   NOT NULL DEFAULT now(),
  updated_at        timestamptz   NOT NULL DEFAULT now(),
  UNIQUE (account_id, external_id),                          -- la misma orden no se registra dos veces
  CHECK (total = subtotal + tax + shipping_cost - discount_total)
);
CREATE INDEX ix_orders_customer ON orders(customer_id, placed_at DESC);
CREATE INDEX ix_orders_account_placed ON orders(account_id, placed_at DESC);
CREATE INDEX ix_orders_account_updated ON orders(account_id, updated_at DESC);   -- filtro por fecha de modificación
CREATE INDEX ix_orders_account_payment_ref ON orders(account_id, payment_reference)
  WHERE payment_reference IS NOT NULL;                                            -- búsqueda por id del pago

CREATE TABLE order_items (
  id            bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  order_id      bigint        NOT NULL REFERENCES orders(id) ON DELETE CASCADE,
  sku           varchar(64)   NOT NULL,
  product_name  varchar(250)  NOT NULL,                      -- foto del nombre al momento de comprar
  unit_price    numeric(12,2) NOT NULL CHECK (unit_price >= 0),
  quantity      integer       NOT NULL CHECK (quantity > 0),
  line_total    numeric(12,2) NOT NULL CHECK (line_total >= 0),
  CHECK (line_total = unit_price * quantity)
);
CREATE INDEX ix_order_items_order ON order_items(order_id);

-- ---------- LINEA DE TIEMPO (y bandeja de salida de webhooks) ----------

CREATE TABLE events (
  id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  account_id  bigint      NOT NULL REFERENCES accounts(id) ON DELETE RESTRICT,
  customer_id bigint      REFERENCES customers(id) ON DELETE SET NULL,
  type        varchar(60) NOT NULL,        -- customer.created, customer.note_added, ...
  payload     jsonb       NOT NULL,
  created_at  timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX ix_events_customer ON events(customer_id, created_at DESC);
CREATE INDEX ix_events_account_created ON events(account_id, created_at DESC);

-- ---------- WEBHOOKS (estructura lista, envio apagado) ----------

CREATE TABLE webhook_subscriptions (
  id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  account_id  bigint        NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
  url         varchar(2000) NOT NULL,
  event_types text[]        NOT NULL,      -- ej: {customer.created,tag.added} o {*}
  secret      varchar(100)  NOT NULL,      -- firma HMAC (hay que poder leerlo para firmar)
  active      boolean       NOT NULL DEFAULT true,
  created_at  timestamptz   NOT NULL DEFAULT now()
);
CREATE INDEX ix_webhook_subs_account ON webhook_subscriptions(account_id) WHERE active;

CREATE TABLE webhook_deliveries (
  id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  event_id        bigint       NOT NULL REFERENCES events(id) ON DELETE CASCADE,
  subscription_id bigint       NOT NULL REFERENCES webhook_subscriptions(id) ON DELETE CASCADE,
  status          varchar(20)  NOT NULL DEFAULT 'pending' CHECK (status IN ('pending', 'delivered', 'failed')),
  attempt         integer      NOT NULL DEFAULT 0,
  response_code   integer,
  response_body   varchar(500),
  attempted_at    timestamptz,
  next_retry_at   timestamptz,
  created_at      timestamptz  NOT NULL DEFAULT now(),
  UNIQUE (event_id, subscription_id)       -- un evento no se encola dos veces para la misma suscripcion
);
CREATE INDEX ix_deliveries_due ON webhook_deliveries(next_retry_at) WHERE status = 'pending';
CREATE INDEX ix_deliveries_subscription ON webhook_deliveries(subscription_id);

-- ---------- SESIONES ----------

-- Claves de ASP.NET Core Data Protection, que cifran la cookie de sesión. Viven en la base
-- para que todas las instancias las compartan y sobrevivan a cada despliegue.
CREATE TABLE data_protection_keys (
  id            integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  friendly_name text,
  xml           text
);
