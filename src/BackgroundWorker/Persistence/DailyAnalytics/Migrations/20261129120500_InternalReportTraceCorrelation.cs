using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.DailyAnalyticsMigrations;

[DbContext(typeof(DailyAnalyticsDbContext))]
[Migration("20261129120500_InternalReportTraceCorrelation")]
public sealed class InternalReportTraceCorrelation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE report_evidence.internal_reports ADD COLUMN "TraceId" text;
        ALTER TABLE report_evidence.internal_reports ADD CONSTRAINT "CK_internal_reports_TraceId"
            CHECK ("TraceId" IS NOT NULL AND "TraceId" ~ '^[0-9a-f]{32}$' AND "TraceId" <> repeat('0', 32)) NOT VALID;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE report_evidence.internal_reports DROP CONSTRAINT "CK_internal_reports_TraceId", DROP COLUMN "TraceId";
        """);
}
