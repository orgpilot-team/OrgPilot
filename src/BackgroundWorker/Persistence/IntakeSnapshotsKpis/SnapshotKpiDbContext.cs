using Microsoft.EntityFrameworkCore;
using OrgPilot.BackgroundWorker.Persistence.Models;

namespace OrgPilot.BackgroundWorker.Persistence;

public sealed class SnapshotKpiDbContext(DbContextOptions<SnapshotKpiDbContext> options) : DbContext(options)
{
    public DbSet<StoredBatch> Batches => Set<StoredBatch>();
    public DbSet<StoredSnapshot> Snapshots => Set<StoredSnapshot>();
    public DbSet<StoredSnapshotBatch> SnapshotBatches => Set<StoredSnapshotBatch>();
    public DbSet<StoredDefinition> Definitions => Set<StoredDefinition>();
    public DbSet<StoredParityReceipt> ParityReceipts => Set<StoredParityReceipt>();
    public DbSet<StoredKpiRun> KpiRuns => Set<StoredKpiRun>();
    public DbSet<StoredKpiPoint> KpiPoints => Set<StoredKpiPoint>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        CanonicalIntakeMapping.Configure(model);
        ReportQueryCheckMapping.Configure(model);
        model.Entity<StoredPeriodRevenueRow>(entity =>
        {
            entity.ToTable("period_revenue", "kpi");
            entity.HasKey(row => row.QueryId).HasName("period_revenue_pkey");
            entity.Property(row => row.QueryId).HasColumnName("query_id")
                .HasColumnType("character varying(64)").HasMaxLength(64).ValueGeneratedNever();
            entity.Property(row => row.ResultHash).HasColumnName("result_hash").HasColumnType("text").IsRequired();
            entity.Property(row => row.Amounts).HasColumnName("amounts").HasColumnType("jsonb").IsRequired();
            entity.HasOne<StoredKpiRun>().WithOne().HasForeignKey<StoredPeriodRevenueRow>(row => row.QueryId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("period_revenue_query_id_fkey");
        });
        model.Entity<StoredPeriodPopulationRow>(entity =>
        {
            entity.ToTable("period_population", "kpi");
            entity.HasKey(row => row.QueryId).HasName("period_population_pkey");
            entity.Property(row => row.QueryId).HasColumnName("query_id")
                .HasColumnType("character varying(64)").HasMaxLength(64).ValueGeneratedNever();
            entity.Property(row => row.ResultHash).HasColumnName("result_hash").HasColumnType("text").IsRequired();
            entity.Property(row => row.Values).HasColumnName("values_json").HasColumnType("jsonb").IsRequired();
            entity.HasOne<StoredKpiRun>().WithOne().HasForeignKey<StoredPeriodPopulationRow>(row => row.QueryId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("period_population_query_id_fkey");
        });
        model.Entity<StoredLongPeriodPopulationRow>(entity =>
        {
            entity.ToTable("long_period_population", "kpi");
            entity.HasKey(row => row.QueryId).HasName("long_period_population_pkey");
            entity.Property(row => row.QueryId).HasColumnName("query_id")
                .HasColumnType("character varying(64)").HasMaxLength(64).ValueGeneratedNever();
            entity.Property(row => row.ResultHash).HasColumnName("result_hash").HasColumnType("text").IsRequired();
            entity.Property(row => row.Values).HasColumnName("values_json").HasColumnType("jsonb").IsRequired();
            entity.HasOne<StoredKpiRun>().WithOne().HasForeignKey<StoredLongPeriodPopulationRow>(row => row.QueryId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("long_period_population_query_id_fkey");
        });
        model.Entity<StoredDashboardSupportRow>(entity =>
        {
            entity.ToTable("dashboard_support", "kpi", table =>
            {
                table.HasCheckConstraint("dashboard_support_status_check", "status IN ('normal','warning','critical')");
                table.HasCheckConstraint("dashboard_support_numerator_check", "numerator>=0");
                table.HasCheckConstraint("dashboard_support_population_check", "population>=0");
                table.HasCheckConstraint("dashboard_support_check", "numerator IS NULL OR (population IS NOT NULL AND numerator<=population)");
            });
            entity.HasKey(row => row.QueryId).HasName("dashboard_support_pkey");
            entity.Property(row => row.QueryId).HasColumnName("query_id")
                .HasColumnType("character varying(64)").HasMaxLength(64).ValueGeneratedNever();
            entity.Property(row => row.ResultHash).HasColumnName("result_hash").HasColumnType("text").IsRequired();
            entity.Property(row => row.Baseline).HasColumnName("baseline").HasColumnType("numeric");
            entity.Property(row => row.Status).HasColumnName("status").HasColumnType("text");
            entity.Property(row => row.Numerator).HasColumnName("numerator").HasColumnType("bigint");
            entity.Property(row => row.Population).HasColumnName("population").HasColumnType("bigint");
            entity.HasOne<StoredKpiRun>().WithOne().HasForeignKey<StoredDashboardSupportRow>(row => row.QueryId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("dashboard_support_query_id_fkey");
        });
        model.HasDefaultSchema("intake");
        model.Entity<StoredBatch>(e =>
        {
            e.ToTable("batches", "intake");
            e.HasKey(x => x.Id).HasName("batches_pkey");
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.Payload).HasColumnType("jsonb").IsRequired();
            e.Property(x => x.TraceId).IsRequired();
            e.HasIndex(x => x.DropDay);
        });
        model.Entity<StoredSnapshot>(e =>
        {
            e.ToTable("snapshots", "snapshots");
            e.HasKey(x => x.Id).HasName("snapshots_pkey");
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.Payload).HasColumnType("jsonb").IsRequired();
            e.Property(x => x.TraceId).IsRequired();
            e.HasIndex(x => x.ReportDay);
        });
        model.Entity<StoredSnapshotBatch>(e =>
        {
            e.ToTable("batch_refs", "snapshots");
            e.HasKey(x => new { x.SnapshotId, x.Ordinal });
            e.Property(x => x.SnapshotId).HasMaxLength(64);
            e.Property(x => x.BatchId).HasMaxLength(64);
            e.HasOne<StoredSnapshot>().WithMany().HasForeignKey(x => x.SnapshotId)
                .OnDelete(DeleteBehavior.NoAction);
            e.HasOne<StoredBatch>().WithMany().HasForeignKey(x => x.BatchId)
                .OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(x => new { x.SnapshotId, x.BatchId }).IsUnique();
        });
        model.Entity<StoredDefinition>(e =>
        {
            e.ToTable("definitions", "kpi", table =>
            {
                table.HasCheckConstraint("CK_definitions_Direction", "\"Direction\" IN (-1, 1)");
                table.HasCheckConstraint("CK_definitions_EscalateAfterDays", "\"EscalateAfterDays\" >= 0");
            });
            e.HasKey(x => x.Id).HasName("definitions_pkey");
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.DictionaryHash).HasMaxLength(64);
            e.HasIndex(x => x.KpiId);
        });
        model.Entity<StoredParityReceipt>(e =>
        {
            e.ToTable("parity_receipts", "kpi");
            e.HasKey(x => x.Id).HasName("parity_receipts_pkey");
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.DefinitionId).HasMaxLength(64).IsRequired();
            e.Property(x => x.SnapshotId).HasMaxLength(64);
            e.Property(x => x.TraceId).IsRequired();
            e.HasOne<StoredDefinition>().WithMany().HasForeignKey(x => x.DefinitionId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("parity_receipts_DefinitionId_fkey");
            e.HasIndex(x => x.DefinitionId);
            e.HasIndex(x => x.SnapshotId);
            e.HasOne<StoredSnapshot>().WithMany().HasForeignKey(x => x.SnapshotId)
                .OnDelete(DeleteBehavior.NoAction);
        });
        model.Entity<StoredKpiRun>(e =>
        {
            e.ToTable("query_runs", "kpi");
            e.HasKey(x => x.Id).HasName("query_runs_pkey");
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.SnapshotId).HasMaxLength(64).IsRequired();
            e.Property(x => x.DefinitionId).HasMaxLength(64).IsRequired();
            e.Property(x => x.TraceId).IsRequired();
            e.HasOne<StoredDefinition>().WithMany().HasForeignKey(x => x.DefinitionId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("query_runs_DefinitionId_fkey");
            e.HasOne<StoredSnapshot>().WithMany().HasForeignKey(x => x.SnapshotId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("query_runs_SnapshotId_fkey");
            e.HasIndex(x => x.DefinitionId);
            e.HasIndex(x => new { x.SnapshotId, x.DefinitionId }).IsUnique();
        });
        model.Entity<StoredKpiPoint>(e =>
        {
            e.ToTable("query_points", "kpi", table => table.HasCheckConstraint("CK_query_points_Status",
                "\"Status\" IN ('available', 'data_unavailable', 'no_population')"));
            e.HasKey(x => new { x.QueryId, x.Ordinal });
            e.Property(x => x.QueryId).HasMaxLength(64);
            e.HasOne<StoredKpiRun>().WithMany().HasForeignKey(x => x.QueryId)
                .OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(x => new { x.QueryId, x.Date, x.Dimension });
        });
    }
}
