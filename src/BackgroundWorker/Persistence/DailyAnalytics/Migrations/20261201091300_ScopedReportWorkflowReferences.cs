using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.DailyAnalyticsMigrations;

[DbContext(typeof(DailyAnalyticsDbContext))]
[Migration("20261201091300_ScopedReportWorkflowReferences")]
public sealed class ScopedReportWorkflowReferences : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION report_evidence.read_scoped_workflow_references(requested_report_id text)
        RETURNS TABLE (observation_id text, workflow_id text, stage integer)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            SELECT observation."ObservationId", observation."WorkflowId", observation."Stage"
            FROM report_evidence.internal_reports report
            JOIN report_evidence.daily_results run ON run."Id" = report."ResultId"
            JOIN workflow.workflow_observations observation ON observation."ResultId" = report."ResultId"
            JOIN scoped_evidence.request_grants grant_row
                ON grant_row.backend_pid = pg_backend_pid()
                AND grant_row.transaction_id = pg_current_xact_id_if_assigned()
                AND grant_row.snapshot_id = run."SnapshotId"
                AND grant_row.organization_version = report."OrganizationVersion"
                AND grant_row.manager_id = report."ManagerId"
                AND grant_row.scope_id = report."ScopeId"
                AND grant_row.resource = 'workflow'
                AND grant_row.purpose = 'monitor-workflows'
            WHERE report."ReportId" = requested_report_id
                AND report."ScopeId" = 'ORG'
                AND report."Evidence" ->> 'SnapshotId' = run."SnapshotId"
                AND report."Evidence" -> 'WorkflowObservationIds' ? observation."ObservationId"
            ORDER BY observation."WorkflowId", observation."Stage", observation."ObservationId"
        $body$;
        REVOKE ALL ON FUNCTION report_evidence.read_scoped_workflow_references(text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_evidence.read_scoped_workflow_references(text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_evidence.read_scoped_workflow_references(text);
        """);
}
