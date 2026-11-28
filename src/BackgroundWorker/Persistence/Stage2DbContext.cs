using Microsoft.EntityFrameworkCore;
using OrgPilot.BackgroundWorker.Modules.Kpi;

namespace OrgPilot.BackgroundWorker.Persistence;

public sealed class StoredBatch
{
    public string Id { get; init; } = null!;
    public int DropDay { get; init; }
    public string Payload { get; init; } = null!;
    public string TraceId { get; init; } = null!;
}

public sealed class StoredSnapshot
{
    public string Id { get; init; } = null!;
    public int ReportDay { get; init; }
    public string Payload { get; init; } = null!;
    public string TraceId { get; init; } = null!;
}

public sealed class StoredSnapshotBatch
{
    public string SnapshotId { get; init; } = null!;
    public int Ordinal { get; init; }
    public string BatchId { get; init; } = null!;
}

public sealed class StoredDefinition
{
    public string Id { get; init; } = null!;
    public string KpiId { get; init; } = null!;
    public string EntityId { get; init; } = null!;
    public string Name { get; init; } = null!;
    public string Unit { get; init; } = null!;
    public int Direction { get; init; }
    public string Rule { get; init; } = null!;
    public decimal? Target { get; init; }
    public decimal? Warn { get; init; }
    public decimal? Crit { get; init; }
    public int EscalateAfterDays { get; init; }
    public string? Dimension { get; init; }
    public string Owner { get; init; } = null!;
    public int? Precision { get; init; }
    public string ReferenceSql { get; init; } = null!;
    public string PostgreSql { get; init; } = null!;
    public string[] Dependencies { get; init; } = null!;
    public KpiWindow Window { get; init; }
    public string DictionaryHash { get; init; } = null!;
}

public sealed class StoredParityReceipt
{
    public string Id { get; init; } = null!;
    public string DefinitionId { get; init; } = null!;
    public string SnapshotId { get; init; } = null!;
    public string ProjectionHash { get; init; } = null!;
    public string ReferenceSqlHash { get; init; } = null!;
    public string PostgreSqlHash { get; init; } = null!;
    public int ReferenceCount { get; init; }
    public int ProductCount { get; init; }
    public bool Passed { get; init; }
    public string[] Differences { get; init; } = null!;
    public string ReferenceResultHash { get; init; } = null!;
    public string ProductResultHash { get; init; } = null!;
    public string TraceId { get; init; } = null!;
}

public sealed class StoredKpiRun
{
    public string Id { get; init; } = null!;
    public string SnapshotId { get; init; } = null!;
    public string DefinitionId { get; init; } = null!;
    public string KpiId { get; init; } = null!;
    public string Unit { get; init; } = null!;
    public int? Precision { get; init; }
    public string ProjectionHash { get; init; } = null!;
    public string Sql { get; init; } = null!;
    public string ResultHash { get; init; } = null!;
    public string TraceId { get; init; } = null!;
}

public sealed class StoredKpiPoint
{
    public string QueryId { get; init; } = null!;
    public int Ordinal { get; init; }
    public DateOnly Date { get; init; }
    public string? Dimension { get; init; }
    public decimal? Value { get; init; }
    public string Status { get; init; } = null!;
}

public sealed class Stage2DbContext(DbContextOptions<Stage2DbContext> options) : DbContext(options)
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
            e.ToTable("query_points", "kpi");
            e.HasKey(x => new { x.QueryId, x.Ordinal });
            e.Property(x => x.QueryId).HasMaxLength(64);
            e.HasOne<StoredKpiRun>().WithMany().HasForeignKey(x => x.QueryId)
                .OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(x => new { x.QueryId, x.Date, x.Dimension });
        });
    }
}
