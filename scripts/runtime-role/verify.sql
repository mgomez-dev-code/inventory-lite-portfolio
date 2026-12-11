-- Read-only administrator verification; run after provisioning AND after every reset.
-- Optional session setting inventory_runtime.role_name matches provision.sql.
-- Set inventory_runtime.expected_login = 'true' only after private credential setup.
-- Default false verifies the safe pre-password state. Never queries password material.
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
DO $verify$
DECLARE
    runtime_name text := coalesce(nullif(current_setting('inventory_runtime.role_name', true), ''), 'inventory_demo_runtime');
    expected_login boolean := coalesce(nullif(current_setting('inventory_runtime.expected_login', true), ''), 'false')::boolean;
    runtime_oid oid;
    item record;
    privilege text;
    expected boolean;
BEGIN
    IF current_setting('server_version_num')::int / 10000 <> 18 THEN
        RAISE EXCEPTION 'Expected PostgreSQL 18';
    END IF;
    SELECT oid INTO STRICT runtime_oid FROM pg_roles WHERE rolname = runtime_name;
    IF EXISTS (SELECT FROM pg_roles WHERE oid = runtime_oid AND
               (rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls
                OR rolinherit OR rolcanlogin <> expected_login))
       -- A non-superuser CREATEROLE administrator can receive ADMIN OPTION on
       -- its newly created role. That does not give runtime any memberships.
       OR EXISTS (SELECT FROM pg_auth_members WHERE member = runtime_oid)
       OR EXISTS (SELECT FROM pg_shdepend WHERE refclassid = 'pg_authid'::regclass
                  AND refobjid = runtime_oid AND deptype = 'o') THEN
        RAISE EXCEPTION 'Unexpected role attributes, memberships, or ownership';
    END IF;
    IF EXISTS (
        SELECT FROM (
            SELECT c.relacl AS acl FROM pg_class c
            UNION ALL SELECT a.attacl FROM pg_attribute a WHERE a.attacl IS NOT NULL
            UNION ALL SELECT d.datacl FROM pg_database d
            UNION ALL SELECT n.nspacl FROM pg_namespace n
            UNION ALL SELECT p.proacl FROM pg_proc p
        ) objects CROSS JOIN LATERAL aclexplode(objects.acl) rights
        WHERE rights.grantee IN (0, runtime_oid) AND rights.is_grantable
    ) THEN
        RAISE EXCEPTION 'Unexpected grant option available to runtime';
    END IF;
    IF NOT has_database_privilege(runtime_oid, current_database(), 'CONNECT')
       OR has_database_privilege(runtime_oid, current_database(), 'CREATE')
       OR has_database_privilege(runtime_oid, current_database(), 'TEMPORARY')
       OR NOT has_schema_privilege(runtime_oid, 'public', 'USAGE') THEN
        RAISE EXCEPTION 'Unexpected database/schema access';
    END IF;
    FOR item IN SELECT oid FROM pg_namespace WHERE nspname !~ '^pg_' AND nspname <> 'information_schema' LOOP
        IF has_schema_privilege(runtime_oid, item.oid, 'CREATE') THEN
            RAISE EXCEPTION 'Runtime must not create schema objects';
        END IF;
    END LOOP;
    FOR item IN SELECT c.oid, n.nspname, c.relname, c.relkind FROM pg_class c
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname !~ '^pg_' AND n.nspname <> 'information_schema'
                  AND c.relkind IN ('r', 'p', 'v', 'm', 'f', 'S') LOOP
        IF item.relkind = 'S' THEN
            IF has_sequence_privilege(runtime_oid, item.oid, 'USAGE,SELECT,UPDATE') THEN
                RAISE EXCEPTION 'Unexpected sequence privileges on %', item.oid::regclass;
            END IF;
        ELSE
            FOREACH privilege IN ARRAY ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER', 'MAINTAIN'] LOOP
                expected := item.nspname = 'public' AND item.relname IN ('Products', 'StockMovements')
                            AND privilege IN ('SELECT', 'MAINTAIN');
                IF has_table_privilege(runtime_oid, item.oid, privilege) <> expected THEN
                    RAISE EXCEPTION 'Unexpected table-level % on %', privilege, item.oid::regclass;
                END IF;
            END LOOP;
        END IF;
    END LOOP;
    FOR item IN SELECT a.attrelid, a.attnum, a.attname, n.nspname, c.relname
                FROM pg_attribute a JOIN pg_class c ON c.oid = a.attrelid
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE a.attnum > 0 AND NOT a.attisdropped
                  AND n.nspname !~ '^pg_' AND n.nspname <> 'information_schema'
                  AND c.relkind IN ('r', 'p', 'v', 'm', 'f') LOOP
        FOREACH privilege IN ARRAY ARRAY['SELECT', 'INSERT', 'UPDATE', 'REFERENCES'] LOOP
            expected := item.nspname = 'public' AND
                ((privilege = 'SELECT' AND item.relname IN ('Products', 'StockMovements'))
                 OR (privilege = 'INSERT' AND
                     ((item.relname = 'Products' AND item.attname = ANY(ARRAY['Name','Sku','NormalizedSku','Category','CategoryKey','UnitPriceCents','LowStockThreshold','Description']))
                      OR (item.relname = 'StockMovements' AND item.attname = ANY(ARRAY['ProductId','Type','Quantity','PostedAtUtc','Note']))))
                 OR (privilege = 'UPDATE' AND item.relname = 'Products'
                     AND item.attname = ANY(ARRAY['Name','Category','CategoryKey','UnitPriceCents','LowStockThreshold','Description'])));
            IF has_column_privilege(runtime_oid, item.attrelid, item.attnum, privilege) <> expected THEN
                RAISE EXCEPTION 'Unexpected column % on %.%', privilege, item.attrelid::regclass, item.attname;
            END IF;
        END LOOP;
    END LOOP;
    IF EXISTS (SELECT FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
               WHERE n.nspname !~ '^pg_' AND n.nspname <> 'information_schema'
                 AND has_function_privilege(runtime_oid, p.oid, 'EXECUTE')) THEN
        RAISE EXCEPTION 'Unexpected executable user/extension routine; audit and explicitly resolve';
    END IF;
    IF to_regclass('public."Products"') IS NULL OR to_regclass('public."StockMovements"') IS NULL THEN
        RAISE EXCEPTION 'Missing inventory tables';
    END IF;
END
$verify$;
SELECT 'Runtime permission contract verified (credentials and branch identity not tested)' AS result;
COMMIT;
