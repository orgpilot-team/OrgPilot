using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261208122000_RestatementCoverage")]
public sealed class RestatementCoverage : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION report_analysis.expected_restatements(p_run text)
        RETURNS int LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp
        AS $body$
            SELECT coalesce(sum(greatest(1,coalesce(jsonb_array_length(p.organization->'Managers'),0))),0)::int
            FROM run_control.restatement_results rr
            LEFT JOIN scoped_evidence.projections p ON p.snapshot_id=rr.original_snapshot_id
            WHERE rr.run_id=p_run
        $body$;
        REVOKE ALL ON FUNCTION report_analysis.expected_restatements(text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.expected_restatements(text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        "DROP FUNCTION report_analysis.expected_restatements(text);");

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => ReportSchemaModel.BuildBaseline(modelBuilder);
}
