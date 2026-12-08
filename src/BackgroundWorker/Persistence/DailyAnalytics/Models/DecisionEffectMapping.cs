using Microsoft.EntityFrameworkCore;
using OrgPilot.BackgroundWorker.Persistence;

namespace OrgPilot.BackgroundWorker.Persistence.Models;

internal static class DecisionEffectMapping
{
    internal static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<EffectDecisionKeyRow>(entity =>
        {
            entity.ToTable("decisions", "decision_follow_up", table =>
            {
                table.ExcludeFromMigrations();
            });
            entity.Property(row => row.Id).HasColumnName("id").HasColumnType("uuid").IsRequired().ValueGeneratedNever();
            entity.HasKey("Id").HasName("decisions_pkey");
        });

        modelBuilder.Entity<EffectSnapshotKeyRow>(entity =>
        {
            entity.ToTable("snapshots", "snapshots", table =>
            {
                table.ExcludeFromMigrations();
            });
            entity.Property(row => row.Id).HasColumnName("Id").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
            entity.HasKey("Id").HasName("snapshots_pkey");
        });

        modelBuilder.Entity<EffectQueryRunKeyRow>(entity =>
        {
            entity.ToTable("query_runs", "kpi", table =>
            {
                table.ExcludeFromMigrations();
            });
            entity.Property(row => row.Id).HasColumnName("Id").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64).ValueGeneratedNever();
            entity.HasKey("Id").HasName("query_runs_pkey");
        });

        modelBuilder.Entity<StoredEffectAssessmentRow>(entity =>
        {
            entity.ToTable("effect_assessments", "decision_follow_up", table =>
            {
                table.HasCheckConstraint("effect_assessments_status_check", "status IN ('too_early','insufficient_data','not_isolatable','improved','worsened','no_change')");
                table.HasCheckConstraint("effect_assessments_assessment_check", "jsonb_typeof(assessment) = 'object'");
            });
            entity.Property(row => row.AssessmentId).HasColumnName("assessment_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.DecisionId).HasColumnName("decision_id").HasColumnType("uuid").IsRequired();
            entity.Property(row => row.ExecutionRef).HasColumnName("execution_ref").HasColumnType("text").IsRequired();
            entity.Property(row => row.ScopeId).HasColumnName("scope_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.SnapshotId).HasColumnName("snapshot_id").HasColumnType("character varying(64)").IsRequired().HasMaxLength(64);
            entity.Property(row => row.EvaluatedThrough).HasColumnName("evaluated_through").HasColumnType("date").IsRequired();
            entity.Property(row => row.Status).HasColumnName("status").HasColumnType("text").IsRequired();
            entity.Property(row => row.Assessment).HasColumnName("assessment").HasColumnType("jsonb").IsRequired();
            entity.Property(row => row.RecordedAt).HasColumnName("recorded_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()").ValueGeneratedOnAdd();
            entity.HasKey("AssessmentId").HasName("effect_assessments_pkey");
            entity.HasIndex(new[] { "DecisionId", "EvaluatedThrough", "RecordedAt" }).HasDatabaseName("assessments_by_decision").IsDescending(false, true, true);
            entity.HasOne<EffectDecisionKeyRow>().WithMany()
                .HasForeignKey("DecisionId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("effect_assessments_decision_id_fkey");
            entity.HasOne<EffectSnapshotKeyRow>().WithMany()
                .HasForeignKey("SnapshotId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("effect_assessments_snapshot_id_fkey");
        });
        modelBuilder.Entity<StoredDailyAnalyticsRun>(entity =>
        {
            // Preserve the existing text column rather than inheriting the referenced varchar(64) mapping.
            entity.Property(row => row.SnapshotId).HasColumnType("text");
            entity.HasOne<EffectSnapshotKeyRow>().WithMany().HasForeignKey(row => row.SnapshotId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_daily_results_snapshot");
        });

        modelBuilder.Entity<StoredSignalOccurrence>(entity =>
        {
            entity.Property(row => row.QueryId).HasColumnType("text");
            entity.HasOne<EffectQueryRunKeyRow>().WithMany().HasForeignKey(row => row.QueryId)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_occurrences_query_run");
            entity.HasOne<StoredWorkflowObservation>().WithMany()
                .HasForeignKey(row => new { row.ResultId, row.CauseReference })
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_occurrences_cause");
        });
    }
}
