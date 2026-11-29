using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261129120100_QueryPointStatusConstraint")]
public sealed class QueryPointStatusConstraint : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE kpi.query_points
            ADD CONSTRAINT "CK_query_points_Status"
            CHECK ("Status" IN ('available', 'data_unavailable', 'no_population'));
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("ALTER TABLE kpi.query_points DROP CONSTRAINT \"CK_query_points_Status\";");
}
