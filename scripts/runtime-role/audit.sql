-- Read-only administrator preflight. Run the whole file on EACH selected branch.
-- No passwords/password verifiers are queried. SQL cannot prove Neon branch identity.
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
SELECT current_database() AS database, current_user AS auditor,
       current_setting('server_version_num')::int / 10000 AS postgres_major;

-- Explicit ACLs AND implicit defaults (NULL ACL is not an empty ACL).
SELECT 'database' AS kind, datname AS object, pg_get_userbyid(datdba) AS owner,
       coalesce(datacl, acldefault('d', datdba))::text AS acl
FROM pg_database WHERE datallowconn ORDER BY datname;
SELECT nspname AS schema, pg_get_userbyid(nspowner) AS owner,
       coalesce(nspacl, acldefault('n', nspowner))::text AS acl
FROM pg_namespace WHERE nspname !~ '^pg_' AND nspname <> 'information_schema'
ORDER BY nspname;
SELECT n.nspname AS schema, c.relname AS object, c.relkind,
       pg_get_userbyid(c.relowner) AS owner,
       coalesce(c.relacl, acldefault(CASE WHEN c.relkind = 'S' THEN 's'::"char"
                                       ELSE 'r'::"char" END, c.relowner))::text AS acl
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname !~ '^pg_' AND n.nspname <> 'information_schema'
  AND c.relkind IN ('r', 'p', 'v', 'm', 'f', 'S') ORDER BY 1, 2;
SELECT a.attrelid::regclass AS object, a.attname AS column, a.attacl::text AS acl
FROM pg_attribute a JOIN pg_class c ON c.oid = a.attrelid
JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE a.attnum > 0 AND NOT a.attisdropped AND a.attacl IS NOT NULL
  AND n.nspname !~ '^pg_' AND n.nspname <> 'information_schema' ORDER BY 1, 2;
SELECT p.oid::regprocedure AS routine, pg_get_userbyid(p.proowner) AS owner,
       p.prosecdef AS security_definer,
       coalesce(p.proacl, acldefault('f', p.proowner))::text AS acl
FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
WHERE n.nspname !~ '^pg_' AND n.nspname <> 'information_schema' ORDER BY 1;
SELECT pg_get_userbyid(defaclrole) AS creator,
       CASE WHEN defaclnamespace = 0 THEN '(all schemas)'
            ELSE defaclnamespace::regnamespace::text END AS schema,
       defaclobjtype AS object_type, defaclacl::text AS acl
FROM pg_default_acl ORDER BY 1, 2, 3;
SELECT rolname, rolsuper, rolcreatedb, rolcreaterole, rolreplication,
       rolbypassrls, rolinherit, rolcanlogin FROM pg_roles ORDER BY rolname;
SELECT pg_get_userbyid(roleid) AS granted_role, pg_get_userbyid(member) AS member,
       admin_option, inherit_option, set_option FROM pg_auth_members ORDER BY 1, 2;
COMMIT;
