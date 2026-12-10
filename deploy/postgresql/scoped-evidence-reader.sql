-- Run as the database administrator after the Backend API migrations.
\set ON_ERROR_STOP on
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = 'orgpilot_scoped_evidence_reader') THEN
        CREATE ROLE orgpilot_scoped_evidence_reader NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS;
    ELSIF EXISTS (
        SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = 'orgpilot_scoped_evidence_reader'
            AND (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolbypassrls OR rolreplication)
    ) THEN
        RAISE EXCEPTION 'The existing scoped evidence reader role has unexpected privileges';
    END IF;
END $$;

GRANT USAGE ON SCHEMA scoped_evidence TO orgpilot_scoped_evidence_reader;
GRANT SELECT ON scoped_evidence.metrics, scoped_evidence.metric_history, scoped_evidence.sales_target, scoped_evidence.workload_totals,
    scoped_evidence.workflows, scoped_evidence.workload, scoped_evidence.workflow_control
    TO orgpilot_scoped_evidence_reader;
GRANT EXECUTE ON FUNCTION scoped_evidence.has_grant(text, text, text, text) TO orgpilot_scoped_evidence_reader;
GRANT EXECUTE ON FUNCTION scoped_evidence.read_workflow_signals(text,text,text) TO orgpilot_scoped_evidence_reader;
GRANT orgpilot_scoped_evidence_reader TO orgpilot_api WITH ADMIN FALSE, INHERIT FALSE, SET TRUE;
