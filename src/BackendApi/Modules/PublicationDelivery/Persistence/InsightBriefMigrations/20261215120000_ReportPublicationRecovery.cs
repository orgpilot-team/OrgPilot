using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261215120000_ReportPublicationRecovery")]
public sealed class ReportPublicationRecovery : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION report_analysis.read_report_recovery_run(p_replay text, p_drop int)
        RETURNS text LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
            SELECT r.id FROM run_control.runs r
            WHERE r.replay_id = p_replay AND r.drop_day = p_drop AND r.state = 'succeeded'
                AND r.due_at <= statement_timestamp()
        $body$;

        CREATE FUNCTION report_analysis.recover_report_version(p_run text, p_report text, p_previous text,
            p_payload text, p_hash text, p_trace text, p_chart_json text, p_chart_hash text)
        RETURNS TABLE(version_ref text, payload_json text, content_hash text, trace_id text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE
            source record;
            saved report_analysis.published_versions%ROWTYPE;
            identity text := 'report-version/' || p_report;
            replay text;
            kind text := CASE WHEN p_previous IS NULL THEN 'as_reported' ELSE 'restated' END;
        BEGIN
            SELECT r.replay_id INTO replay FROM run_control.runs r
                WHERE r.id = p_run AND r.state = 'succeeded' AND r.due_at <= statement_timestamp();
            IF NOT FOUND THEN
                RAISE EXCEPTION 'No completed and closed recovery source' USING ERRCODE = '22023';
            END IF;

            SELECT r.report_day, r.manager_id INTO source
            FROM (
                SELECT s.report_day, s.manager_id FROM report_analysis.read_scheduled_reports(p_run) s
                    WHERE p_previous IS NULL AND s.report_id = p_report
                UNION ALL
                SELECT s.report_day, s.manager_id FROM report_analysis.read_restatement_reports(p_run) s
                    WHERE p_previous IS NOT NULL AND s.report_id = p_report
            ) r;
            IF NOT FOUND THEN
                RAISE EXCEPTION 'No eligible canonical recovery source' USING ERRCODE = '22023';
            END IF;
            PERFORM pg_advisory_xact_lock(hashtextextended(jsonb_build_array(
                replay, source.report_day, source.manager_id)::text, 0));

            -- Resolve lineage again while holding the same publication lock as scheduled publication.
            SELECT r.* INTO source
            FROM (
                SELECT s.*, NULL::text AS previous_ref, NULL::text AS original_ref, NULL::text AS reason
                    FROM report_analysis.read_scheduled_reports(p_run) s WHERE p_previous IS NULL
                UNION ALL
                SELECT s.* FROM report_analysis.read_restatement_reports(p_run) s WHERE p_previous IS NOT NULL
            ) r WHERE r.report_id = p_report;
            IF NOT FOUND OR source.previous_ref IS DISTINCT FROM p_previous
                OR jsonb_typeof(p_payload::jsonb) IS DISTINCT FROM 'object'
                OR p_payload::jsonb->>'manager_id' IS DISTINCT FROM source.manager_id
                OR p_payload::jsonb->>'report_day' IS DISTINCT FROM source.report_day::text
                OR encode(sha256(convert_to(p_payload, 'UTF8')), 'hex') IS DISTINCT FROM p_hash THEN
                RAISE EXCEPTION 'Invalid recovered report identity, lineage or payload' USING ERRCODE = '22023';
            END IF;

            SELECT v.* INTO saved FROM report_analysis.published_versions v WHERE v.version_ref = identity;
            IF FOUND THEN
                IF saved.run_id IS DISTINCT FROM p_run OR saved.report_id IS DISTINCT FROM p_report
                    OR saved.predecessor_ref IS DISTINCT FROM p_previous OR saved.version_kind IS DISTINCT FROM kind THEN
                    RAISE EXCEPTION 'Published report version cannot change' USING ERRCODE = '22023';
                END IF;
                RETURN QUERY SELECT saved.version_ref, saved.payload_json, saved.content_hash, saved.trace_id;
                RETURN;
            END IF;

            IF p_previous IS NOT NULL AND EXISTS (
                SELECT 1 FROM report_analysis.published_versions v WHERE v.predecessor_ref = p_previous
            ) THEN
                RAISE EXCEPTION 'Restatement predecessor already has a successor' USING ERRCODE = '55000';
            END IF;
            IF p_chart_json IS NULL OR p_chart_hash IS NULL OR
                encode(sha256(convert_to(p_chart_json, 'UTF8')), 'hex') IS DISTINCT FROM p_chart_hash THEN
                p_chart_json := NULL;
                p_chart_hash := NULL;
            END IF;
            INSERT INTO report_analysis.published_versions (version_ref, replay_id, run_id, report_id,
                report_day, manager_id, scope_id, snapshot_id, organization_version, policy_version,
                configuration_version, version_kind, predecessor_ref, original_ref, restatement_reason,
                validation_receipt_ref, payload_json, content_hash, trace_id, chart_bundle_json, chart_bundle_hash)
            VALUES (identity, replay, p_run, p_report, source.report_day, source.manager_id, source.scope_id,
                source.snapshot_id, source.organization_version, source.policy_version, source.configuration_version,
                kind, p_previous, source.original_ref, source.reason, identity || '/validation',
                p_payload, p_hash, p_trace, p_chart_json, p_chart_hash)
            RETURNING * INTO saved;
            RETURN QUERY SELECT saved.version_ref, saved.payload_json, saved.content_hash, saved.trace_id;
        END
        $body$;

        REVOKE ALL ON FUNCTION report_analysis.read_report_recovery_run(text,int),
            report_analysis.recover_report_version(text,text,text,text,text,text,text,text)
            FROM PUBLIC, orgpilot_api, orgpilot_agent_runtime, orgpilot_worker;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_analysis.recover_report_version(text,text,text,text,text,text,text,text);
        DROP FUNCTION report_analysis.read_report_recovery_run(text,int);
        """);
}
