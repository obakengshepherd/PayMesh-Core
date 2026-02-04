-- ═══════════════════════════════════════════════════════════════════════════
-- PayMesh Core – Database Bootstrap
-- Mounted into /docker-entrypoint-initdb.d/ in the postgres container.
-- Runs ONCE on first start when the data volume is empty.
-- ═══════════════════════════════════════════════════════════════════════════

-- ── Create the shared application user
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'paymesh') THEN
        CREATE ROLE paymesh WITH LOGIN PASSWORD 'paymesh_dev';
    END IF;
END
$$;

-- ── Payments database
CREATE DATABASE paymesh_payments
    OWNER     = paymesh
    ENCODING  = 'UTF8'
    LC_COLLATE = 'en_US.UTF-8'
    LC_CTYPE   = 'en_US.UTF-8'
    TEMPLATE  = template0;

GRANT ALL PRIVILEGES ON DATABASE paymesh_payments TO paymesh;

-- ── Settlements database
CREATE DATABASE paymesh_settlements
    OWNER     = paymesh
    ENCODING  = 'UTF8'
    LC_COLLATE = 'en_US.UTF-8'
    LC_CTYPE   = 'en_US.UTF-8'
    TEMPLATE  = template0;

GRANT ALL PRIVILEGES ON DATABASE paymesh_settlements TO paymesh;

-- ── Reversals database
CREATE DATABASE paymesh_reversals
    OWNER     = paymesh
    ENCODING  = 'UTF8'
    LC_COLLATE = 'en_US.UTF-8'
    LC_CTYPE   = 'en_US.UTF-8'
    TEMPLATE  = template0;

GRANT ALL PRIVILEGES ON DATABASE paymesh_reversals TO paymesh;

-- ── Reconciliation database
CREATE DATABASE paymesh_reconciliation
    OWNER     = paymesh
    ENCODING  = 'UTF8'
    LC_COLLATE = 'en_US.UTF-8'
    LC_CTYPE   = 'en_US.UTF-8'
    TEMPLATE  = template0;

GRANT ALL PRIVILEGES ON DATABASE paymesh_reconciliation TO paymesh;

-- ── Extensions (enable per-database via \c if needed; here added to default)
-- Note: pgcrypto gives us gen_random_uuid() which EF Core may use.
-- Connect to each DB individually if you need per-DB extensions.
\c paymesh_payments
CREATE EXTENSION IF NOT EXISTS pgcrypto;
GRANT USAGE ON SCHEMA public TO paymesh;

\c paymesh_settlements
CREATE EXTENSION IF NOT EXISTS pgcrypto;
GRANT USAGE ON SCHEMA public TO paymesh;

\c paymesh_reversals
CREATE EXTENSION IF NOT EXISTS pgcrypto;
GRANT USAGE ON SCHEMA public TO paymesh;

\c paymesh_reconciliation
CREATE EXTENSION IF NOT EXISTS pgcrypto;
GRANT USAGE ON SCHEMA public TO paymesh;
