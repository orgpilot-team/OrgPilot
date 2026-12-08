using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261208100000_ReportQueryCheckSchemaModel")]
public sealed class ReportQueryCheckSchemaModel : Migration
{
    // ReportQueryRecheck already created this table and its security functions.
    // Adopt its existing shape without changing data or physical schema.
    protected override void Up(MigrationBuilder migrationBuilder)
    {
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildBaseline(modelBuilder);

    internal static void BuildBaseline(ModelBuilder modelBuilder)
    {
        CanonicalIntakeSchemaModel.BuildBaseline(modelBuilder);
        modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.StoredReportQueryCheckRow", entity =>
        {
            entity.ToTable("report_query_checks", "kpi");
            entity.Property<string>("QueryId").HasColumnName("query_id")
                .HasColumnType("character varying(64)").HasMaxLength(64).ValueGeneratedNever();
            entity.Property<string>("ResultHash").HasColumnName("result_hash").HasColumnType("text").IsRequired();
            entity.Property<DateTimeOffset>("CheckedAt").HasColumnName("checked_at")
                .HasColumnType("timestamp with time zone").HasDefaultValueSql("clock_timestamp()").ValueGeneratedOnAdd();
            entity.Property<string>("TraceId").HasColumnName("trace_id").HasColumnType("text").IsRequired();
            entity.HasKey("QueryId").HasName("report_query_checks_pkey");
        });

        modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.StoredReportQueryCheckRow", entity =>
        {
            entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredKpiRun", null).WithOne()
                .HasForeignKey("OrgPilot.BackgroundWorker.Persistence.Models.StoredReportQueryCheckRow", "QueryId")
                .OnDelete(DeleteBehavior.NoAction).IsRequired().HasConstraintName("report_query_checks_query_id_fkey");
        });
    }
}
