using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261207175000_RestatementPublication")]
public sealed class RestatementPublication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE report_analysis.published_versions ADD COLUMN original_ref text
            REFERENCES report_analysis.published_versions(version_ref);
        ALTER TABLE report_analysis.published_versions ADD COLUMN restatement_reason text;
        ALTER TABLE report_analysis.published_versions ADD CONSTRAINT restatement_lineage_required
            CHECK ((version_kind='restated') = (original_ref IS NOT NULL AND restatement_reason IS NOT NULL))
            NOT VALID;

        CREATE FUNCTION report_analysis.read_restatement_reports(p_run text)
        RETURNS TABLE(report_id text, manager_id text, scope_id text, snapshot_id text, organization_version text,
            policy_version text, configuration_version text, report_day int, due_at timestamptz,
            exported boolean, expected_managers int, previous_ref text, original_ref text, reason text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
            SELECT r."ReportId",r."ManagerId",r."ScopeId",d."SnapshotId",r."OrganizationVersion",
                p.policy_version,r."Evidence"#>>'{Versions,Configuration}',d."ReportDay",run.due_at,
                EXISTS (SELECT 1 FROM report_analysis.published_versions v WHERE v.run_id=p_run
                    AND v.report_id=r."ReportId" AND v.version_kind='restated'),
                jsonb_array_length(p.organization->'Managers'),previous.version_ref,original.version_ref,rr.reason
            FROM run_control.restatement_results rr
            JOIN run_control.runs run ON run.id=rr.run_id AND run.state='succeeded'
            JOIN run_control.runs historical ON historical.id=rr.original_run_id
                AND historical.replay_id=run.replay_id AND historical.drop_day<run.drop_day
            JOIN report_evidence.daily_results d ON d."Id"=rr.result_id AND d."ReportDay"=historical.drop_day+1
            JOIN report_evidence.internal_reports r ON r."ResultId"=d."Id"
            JOIN scoped_evidence.projections p ON p.snapshot_id=d."SnapshotId"
                AND p.organization_version=r."OrganizationVersion"
            JOIN report_analysis.published_versions original ON original.run_id=historical.id
                AND original.manager_id=r."ManagerId" AND original.version_kind='as_reported'
                AND original.snapshot_id=rr.original_snapshot_id
                AND original.organization_version=r."OrganizationVersion"
                AND original.scope_id=r."ScopeId" AND original.policy_version=p.policy_version
                AND original.configuration_version=r."Evidence"#>>'{Versions,Configuration}'
            JOIN LATERAL (
                SELECT v.version_ref FROM report_analysis.published_versions v
                WHERE v.replay_id=run.replay_id AND v.report_day=d."ReportDay"
                    AND v.manager_id=r."ManagerId" AND v.run_id<>p_run
                    AND (v.version_ref=original.version_ref OR v.original_ref=original.version_ref)
                ORDER BY v.published_at DESC,v.version_ref DESC LIMIT 1
            ) previous ON true
            WHERE rr.run_id=p_run AND r."Candidate"->>'Id'=r."ReportId" AND r."Evidence"->>'Id'=r."EvidenceId"
            ORDER BY d."ReportDay",r."ManagerId"
        $body$;

        CREATE FUNCTION report_analysis.publish_restated_report(p_run text,p_report text,p_previous text,
            p_payload text,p_hash text,p_trace text)
        RETURNS TABLE(version_ref text,payload_json text,content_hash text,trace_id text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp
        AS $body$
        DECLARE
            source record;
            saved report_analysis.published_versions%ROWTYPE;
            identity text;
        BEGIN
            SELECT r.*,run.replay_id INTO source FROM report_analysis.read_restatement_reports(p_run) r
                JOIN run_control.runs run ON run.id=p_run WHERE r.report_id=p_report;
            IF NOT FOUND OR source.previous_ref IS DISTINCT FROM p_previous
                OR p_payload::jsonb->>'manager_id' IS DISTINCT FROM source.manager_id
                OR p_payload::jsonb->>'report_day' IS DISTINCT FROM source.report_day::text
                OR encode(sha256(convert_to(p_payload,'UTF8')),'hex') IS DISTINCT FROM p_hash THEN
                RAISE EXCEPTION 'Invalid historical publication' USING ERRCODE='22023';
            END IF;
            PERFORM pg_advisory_xact_lock(hashtextextended(jsonb_build_array(
                source.replay_id,source.report_day,source.manager_id)::text,0));
            identity := 'report-version/' || p_report;
            SELECT v.* INTO saved FROM report_analysis.published_versions v WHERE v.version_ref=identity;
            IF FOUND THEN
                IF saved.run_id IS DISTINCT FROM p_run OR saved.payload_json IS DISTINCT FROM p_payload
                    OR saved.content_hash IS DISTINCT FROM p_hash OR saved.predecessor_ref IS DISTINCT FROM p_previous THEN
                    RAISE EXCEPTION 'Restated version is immutable' USING ERRCODE='22023';
                END IF;
                RETURN QUERY SELECT saved.version_ref,saved.payload_json,saved.content_hash,saved.trace_id;
                RETURN;
            END IF;
            IF clock_timestamp() >= source.due_at OR EXISTS(
                SELECT 1 FROM report_analysis.published_versions v WHERE v.predecessor_ref=p_previous) THEN
                RAISE EXCEPTION 'Restatement deadline or predecessor is invalid' USING ERRCODE='55000';
            END IF;
            INSERT INTO report_analysis.published_versions(version_ref,replay_id,run_id,report_id,
                report_day,manager_id,scope_id,snapshot_id,organization_version,policy_version,
                configuration_version,version_kind,predecessor_ref,original_ref,restatement_reason,
                validation_receipt_ref,payload_json,content_hash,trace_id)
            VALUES(identity,source.replay_id,p_run,p_report,source.report_day,source.manager_id,
                source.scope_id,source.snapshot_id,source.organization_version,source.policy_version,
                source.configuration_version,'restated',p_previous,source.original_ref,source.reason,
                identity||'/validation',p_payload,p_hash,p_trace)
            RETURNING * INTO saved;
            RETURN QUERY SELECT saved.version_ref,saved.payload_json,saved.content_hash,saved.trace_id;
        END
        $body$;
        REVOKE ALL ON FUNCTION report_analysis.read_restatement_reports(text),
            report_analysis.publish_restated_report(text,text,text,text,text,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.read_restatement_reports(text),
            report_analysis.publish_restated_report(text,text,text,text,text,text) TO orgpilot_api;
        """);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_analysis.publish_restated_report(text,text,text,text,text,text);
        DROP FUNCTION report_analysis.read_restatement_reports(text);
        ALTER TABLE report_analysis.published_versions DROP CONSTRAINT restatement_lineage_required;
        ALTER TABLE report_analysis.published_versions DROP COLUMN original_ref, DROP COLUMN restatement_reason;
        """);
}
