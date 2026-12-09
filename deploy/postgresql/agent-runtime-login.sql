-- Fresh-volume init or explicit administrator provisioning on an existing database.
-- Do not change the NOLOGIN privilege role defined by agent-runtime-role.sql.
\set ON_ERROR_STOP on
\set agent_password ''
\getenv agent_password ORGPILOT_AGENT_RUNTIME_PASSWORD
SELECT length(:'agent_password') > 0 AS provision_agent \gset
\if :provision_agent

SELECT NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = 'orgpilot_agent_login')
    AS create_agent_login \gset
\if :create_agent_login
CREATE ROLE orgpilot_agent_login LOGIN PASSWORD :'agent_password'
    NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
\endif

DO $check$
BEGIN
    IF EXISTS (
        SELECT 1 FROM pg_catalog.pg_roles r WHERE r.rolname = 'orgpilot_agent_login'
            AND (NOT r.rolcanlogin OR r.rolinherit OR r.rolsuper OR r.rolcreatedb
                OR r.rolcreaterole OR r.rolreplication OR r.rolbypassrls)
    ) OR EXISTS (
        SELECT 1 FROM pg_catalog.pg_auth_members m
        JOIN pg_catalog.pg_roles login_role ON login_role.oid = m.member
        JOIN pg_catalog.pg_roles granted_role ON granted_role.oid = m.roleid
        WHERE login_role.rolname = 'orgpilot_agent_login'
            AND (granted_role.rolname <> 'orgpilot_agent_runtime'
                OR m.admin_option OR m.inherit_option OR NOT m.set_option)
    ) THEN
        RAISE EXCEPTION 'Existing Agent Runtime login has unexpected attributes or memberships';
    END IF;
END
$check$;

GRANT CONNECT ON DATABASE orgpilot TO orgpilot_agent_login;
GRANT orgpilot_agent_runtime TO orgpilot_agent_login WITH ADMIN FALSE, INHERIT FALSE, SET TRUE;
-- Existing passwords are not changed by re-running this script.
\endif
\unset agent_password
