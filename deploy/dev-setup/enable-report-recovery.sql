-- Run as the schema owner on the local development database only, after the final validation migration.
-- The Backend additionally requires Development, AgentReports:RecoveryEnabled and a signed request.
BEGIN;
REVOKE EXECUTE ON FUNCTION report_analysis.recover_report_version(text, text, text, text, text, text, text, text)
    FROM orgpilot_api;
GRANT EXECUTE ON FUNCTION report_analysis.read_report_recovery_run(text, int),
    report_analysis.read_existing_recovery_version(text, text),
    report_analysis.recover_validated_report(text, text, text, text, text, text, text, text, jsonb, jsonb)
    TO orgpilot_api;
COMMIT;
