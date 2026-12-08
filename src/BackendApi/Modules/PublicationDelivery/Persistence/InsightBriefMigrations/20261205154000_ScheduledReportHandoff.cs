using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261205154000_ScheduledReportHandoff")]
public sealed class ScheduledReportHandoff : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- Narrow receipt-based indexes for Backend scheduling and publication only.
        CREATE FUNCTION report_analysis.read_scheduled_reports(p_run text)
        RETURNS TABLE(report_id text, manager_id text, scope_id text, snapshot_id text, organization_version text,
            policy_version text, configuration_version text, report_day int, due_at timestamptz,
            exported boolean, expected_managers int)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
            SELECT r."ReportId",r."ManagerId",r."ScopeId", d."SnapshotId",r."OrganizationVersion",
                p.policy_version,r."Evidence"#>>'{Versions,Configuration}',d."ReportDay",run.due_at,
                EXISTS (
                    SELECT 1 FROM submission.export_receipts e WHERE e.artifact_ref = 'canonical-report/' || r."ReportId"
                        AND e.exported_at <= run.due_at
                ),
                jsonb_array_length(p.organization->'Managers')
            FROM run_control.runs run
            JOIN run_control.jobs job ON job.run_id = run.id AND job.stage = 'report-evidence' AND job.state = 'succeeded'
            JOIN report_evidence.daily_results d ON d."Id" = job.result
            JOIN report_evidence.internal_reports r ON r."ResultId" = d."Id"
            JOIN scoped_evidence.projections p ON p.snapshot_id = d."SnapshotId"
                AND p.organization_version = r."OrganizationVersion"
            WHERE run.id = p_run AND run.state = 'succeeded'
                AND r."Candidate"->>'Id' = r."ReportId" AND r."Evidence"->>'Id' = r."EvidenceId"
            ORDER BY r."ManagerId",r."ReportId"
        $body$;

        CREATE FUNCTION report_analysis.read_scheduled_writer(p_run text,p_job text)
        RETURNS TABLE(job_state text, input_json text, narrative text, insights text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
            SELECT j.state,i.input_json::text,w.narrative::text,
                coalesce((SELECT jsonb_agg(jsonb_build_object(
                    'block_id',b.block_id,'episode_id',b.episode_id,'analysis_output',b.output_json::jsonb)
                    ORDER BY b.episode_id,b.block_id)
                    FROM report_analysis.writer_insights(j) b),'[]'::jsonb)::text
            FROM agent_jobs.jobs j
            LEFT JOIN report_analysis.input_contexts i ON i.job_id = j.job_id AND i.context_ref = j.input_context_ref
            LEFT JOIN report_analysis.writer_outputs w ON w.job_id = j.job_id AND w.result_ref = j.result_ref
                AND w.validation_receipt_ref = j.validation_receipt_ref AND w.report_id = j.trusted_context->>'subject_ref'
            WHERE j.run_id = p_run AND j.job_id = p_job AND j.job_type = 'WriteManagerReport' AND j.plan_sealed_at IS NOT NULL
                AND EXISTS (SELECT 1 FROM report_analysis.read_scheduled_reports(p_run) r
                    WHERE r.report_id = j.trusted_context->>'subject_ref' AND r.manager_id = j.trusted_context->>'actor_id'
                        AND r.snapshot_id = j.trusted_context->>'snapshot_id')
        $body$;
        REVOKE ALL ON FUNCTION report_analysis.read_scheduled_reports(text),
            report_analysis.read_scheduled_writer(text,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.read_scheduled_reports(text),
            report_analysis.read_scheduled_writer(text,text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_analysis.read_scheduled_writer(text,text);
        DROP FUNCTION report_analysis.read_scheduled_reports(text);
        """);
}
