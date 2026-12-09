using Microsoft.EntityFrameworkCore;

namespace OrgPilot.BackgroundWorker.Persistence.Models;

internal static class ReportQueryCheckMapping
{
    internal static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StoredReportQueryCheckRow>(entity =>
        {
            entity.ToTable("report_query_checks", "kpi");
            entity.HasKey(row => row.QueryId).HasName("report_query_checks_pkey");
            entity.Property(row => row.QueryId).HasColumnName("query_id")
                .HasColumnType("character varying(64)").HasMaxLength(64).ValueGeneratedNever();
            entity.Property(row => row.ResultHash).HasColumnName("result_hash").HasColumnType("text").IsRequired();
            entity.Property(row => row.CheckedAt).HasColumnName("checked_at")
                .HasColumnType("timestamp with time zone").HasDefaultValueSql("clock_timestamp()");
            entity.Property(row => row.TraceId).HasColumnName("trace_id").HasColumnType("text").IsRequired();
            entity.HasOne<StoredKpiRun>().WithOne()
                .HasForeignKey<StoredReportQueryCheckRow>(row => row.QueryId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("report_query_checks_query_id_fkey");
        });
    }
}
