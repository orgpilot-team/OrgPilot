using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.DailyAnalyticsMigrations;

[DbContext(typeof(DailyAnalyticsDbContext))]
[Migration("20261201091100_ScopedInternalReportRead")]
public sealed class ScopedInternalReportRead : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION report_evidence.read_scoped_report(report_id text)
        RETURNS TABLE (evidence_id text, query_ids jsonb, numbers jsonb)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            SELECT report."EvidenceId", report."Evidence" -> 'QueryIds', report."Candidate" -> 'Numbers'
            FROM report_evidence.internal_reports report
            JOIN report_evidence.daily_results run ON run."Id" = report."ResultId"
            JOIN scoped_evidence.request_grants grant_row
                ON grant_row.backend_pid = pg_backend_pid()
                AND grant_row.transaction_id = pg_current_xact_id_if_assigned()
                AND grant_row.snapshot_id = run."SnapshotId"
                AND grant_row.organization_version = report."OrganizationVersion"
                AND grant_row.manager_id = report."ManagerId"
                AND grant_row.scope_id = report."ScopeId"
                AND grant_row.resource = 'report-package'
                AND grant_row.purpose = 'monitor-performance'
            WHERE report."ReportId" = report_id
                AND report."Candidate" ->> 'Id' = report."ReportId"
                AND report."Candidate" ->> 'EvidenceId' = report."EvidenceId"
                AND report."Evidence" ->> 'Id' = report."EvidenceId"
                AND report."Evidence" ->> 'SnapshotId' = run."SnapshotId"
                AND report."Evidence" #>> '{Versions,Organization}' = report."OrganizationVersion"
                AND report."Candidate" -> 'Scope' = report."Evidence" -> 'Scope'
                AND report."Evidence" #>> '{Scope,ManagerId}' = report."ManagerId"
                AND report."Evidence" #>> '{Scope,EntityId}' = report."ScopeId"
                AND report."Evidence" #>> '{Scope,OrganizationVersion}' = report."OrganizationVersion"
                AND jsonb_typeof(report."Candidate" -> 'Numbers') = 'array'
                AND jsonb_typeof(report."Evidence" -> 'QueryIds') = 'array';
        $body$;
        REVOKE ALL ON FUNCTION report_evidence.read_scoped_report(text) FROM PUBLIC;
        GRANT USAGE ON SCHEMA report_evidence TO orgpilot_api;
        GRANT EXECUTE ON FUNCTION report_evidence.read_scoped_report(text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_evidence.read_scoped_report(text);
        REVOKE USAGE ON SCHEMA report_evidence FROM orgpilot_api;
        """);
}
