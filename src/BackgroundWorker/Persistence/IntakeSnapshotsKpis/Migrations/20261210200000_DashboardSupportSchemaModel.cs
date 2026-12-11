using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261210200000_DashboardSupportSchemaModel")]
public sealed class DashboardSupportSchemaModel : Migration
{
    // Adopt the existing table from DashboardSupport without altering its
    // contents, constraints, security-definer functions or grants.
    protected override void Up(MigrationBuilder migrationBuilder) { }
    protected override void Down(MigrationBuilder migrationBuilder) { }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildModel(modelBuilder);

    internal static void BuildModel(ModelBuilder modelBuilder)
    {
        DashboardThirtyDayPeriods.BuildModel(modelBuilder);
        modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.StoredDashboardSupportRow", entity =>
        {
            entity.ToTable("dashboard_support", "kpi", table =>
            {
                table.HasCheckConstraint("dashboard_support_status_check", "status IN ('normal','warning','critical')");
                table.HasCheckConstraint("dashboard_support_numerator_check", "numerator>=0");
                table.HasCheckConstraint("dashboard_support_population_check", "population>=0");
                table.HasCheckConstraint("dashboard_support_check", "numerator IS NULL OR (population IS NOT NULL AND numerator<=population)");
            });
            entity.Property<string>("QueryId").HasColumnName("query_id")
                .HasColumnType("character varying(64)").HasMaxLength(64).ValueGeneratedNever();
            entity.Property<string>("ResultHash").HasColumnName("result_hash").HasColumnType("text").IsRequired();
            entity.Property<decimal?>("Baseline").HasColumnName("baseline").HasColumnType("numeric");
            entity.Property<string>("Status").HasColumnName("status").HasColumnType("text");
            entity.Property<long?>("Numerator").HasColumnName("numerator").HasColumnType("bigint");
            entity.Property<long?>("Population").HasColumnName("population").HasColumnType("bigint");
            entity.HasKey("QueryId").HasName("dashboard_support_pkey");
            entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredKpiRun", null).WithOne()
                .HasForeignKey("OrgPilot.BackgroundWorker.Persistence.Models.StoredDashboardSupportRow", "QueryId")
                .OnDelete(DeleteBehavior.NoAction).IsRequired().HasConstraintName("dashboard_support_query_id_fkey");
        });
    }
}
