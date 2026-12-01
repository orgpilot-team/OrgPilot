-- Run as the database administrator when provisioning an existing installation.
\set ON_ERROR_STOP on

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = 'orgpilot_agent_runtime') THEN
        CREATE ROLE orgpilot_agent_runtime
            NOLOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
    ELSIF EXISTS (
        SELECT 1
        FROM pg_catalog.pg_roles AS runtime_role
        WHERE runtime_role.rolname = 'orgpilot_agent_runtime'
            AND (runtime_role.rolcanlogin OR runtime_role.rolinherit OR runtime_role.rolsuper
                OR runtime_role.rolcreatedb OR runtime_role.rolcreaterole OR runtime_role.rolreplication
                OR runtime_role.rolbypassrls OR EXISTS (
                    SELECT 1 FROM pg_catalog.pg_auth_members AS membership
                    WHERE membership.member = runtime_role.oid
                ))
    ) THEN
        RAISE EXCEPTION 'The existing Agent Runtime role has unexpected attributes or role memberships';
    END IF;
END $$;

-- The Agent Job schema owns future job-scoped grants. Provisioning grants no object access.
