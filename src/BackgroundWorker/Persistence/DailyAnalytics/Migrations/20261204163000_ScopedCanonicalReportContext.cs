using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.DailyAnalyticsMigrations;

[DbContext(typeof(DailyAnalyticsDbContext))]
[Migration("20261204163000_ScopedCanonicalReportContext")]
public sealed class ScopedCanonicalReportContext : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- Internal Backend source, not a model or browser-facing projection.
        -- Reuse the existing report integrity gate and the same transaction-bound grant.
        CREATE FUNCTION report_evidence.read_scoped_canonical(p_report text)
        RETURNS TABLE (result_id text, report_day int, cutoff date, candidate jsonb, evidence jsonb)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            SELECT r."ResultId", d."ReportDay", d."Cutoff", r."Candidate", r."Evidence"
            FROM report_evidence.internal_reports r
            JOIN report_evidence.daily_results d ON d."Id" = r."ResultId"
            JOIN scoped_evidence.request_grants g ON g.backend_pid = pg_backend_pid()
                AND g.transaction_id = pg_current_xact_id_if_assigned()
                AND g.snapshot_id = d."SnapshotId" AND g.organization_version = r."OrganizationVersion"
                AND g.manager_id = r."ManagerId" AND g.scope_id = r."ScopeId"
                AND g.resource = 'report-package' AND g.purpose = 'monitor-performance'
            WHERE r."ReportId" = p_report
                AND EXISTS (SELECT 1 FROM report_evidence.read_scoped_report(p_report) s
                    WHERE s.evidence_id = r."EvidenceId")
        $body$;
        REVOKE ALL ON FUNCTION report_evidence.read_scoped_canonical(text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_evidence.read_scoped_canonical(text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP FUNCTION report_evidence.read_scoped_canonical(text);");
}
