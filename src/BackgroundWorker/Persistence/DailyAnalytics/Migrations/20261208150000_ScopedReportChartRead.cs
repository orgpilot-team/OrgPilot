using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.DailyAnalyticsMigrations;

[DbContext(typeof(DailyAnalyticsDbContext))]
[Migration("20261208150000_ScopedReportChartRead")]
public sealed class ScopedReportChartRead : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- Read-only capability for the existing transaction-bound report-package grant.
        -- This does not grant direct access to the chart table or publish a chart.
        CREATE FUNCTION report_evidence.read_scoped_chart_bundle(p_report text)
        RETURNS TABLE (version_ref text, evidence_id text, policy_version text,
            content_json text, content_hash text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            SELECT c."VersionRef", c."EvidenceId", c."PolicyVersion", c."ContentJson", c."ContentHash"
            FROM report_evidence.read_scoped_canonical(p_report) source
            JOIN report_evidence.internal_reports r ON r."ResultId" = source.result_id
                AND r."ReportId" = p_report
                AND r."Candidate" = source.candidate AND r."Evidence" = source.evidence
            JOIN report_evidence.report_chart_sets c ON c."ResultId" = r."ResultId"
                AND c."ManagerId" = r."ManagerId"
                AND c."ReportId" = r."ReportId"
                AND c."ScopeId" = r."ScopeId"
                AND c."EvidenceId" = r."EvidenceId"
                AND c."SnapshotId" = source.evidence->>'SnapshotId'
                AND c."VersionRef" = 'report-version/' || r."ReportId"
            WHERE encode(sha256(convert_to(c."ContentJson", 'UTF8')), 'hex') = c."ContentHash"
        $body$;
        REVOKE ALL ON FUNCTION report_evidence.read_scoped_chart_bundle(text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_evidence.read_scoped_chart_bundle(text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP FUNCTION report_evidence.read_scoped_chart_bundle(text);");
}
