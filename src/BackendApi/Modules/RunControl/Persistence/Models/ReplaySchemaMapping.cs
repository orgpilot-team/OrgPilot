using Microsoft.EntityFrameworkCore;

namespace OrgPilot.BackendApi.Modules.RunControl.Persistence.Models;

internal static class ReplaySchemaMapping
{
    internal static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ReplayRunsRow>(entity =>
        {
            entity.ToTable("runs", "run_control", table =>
            {
                table.HasCheckConstraint("runs_drop_day_check", "drop_day >= 0");
                table.HasCheckConstraint("runs_state_check", "state IN ('queued','succeeded','incomplete')");
            });
            entity.Property(row => row.Id).HasColumnName("id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ReplayId).HasColumnName("replay_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.DropDay).HasColumnName("drop_day").HasColumnType("integer").IsRequired();
            entity.Property(row => row.Plan).HasColumnName("plan").HasColumnType("jsonb").IsRequired();
            entity.Property(row => row.DueAt).HasColumnName("due_at").HasColumnType("timestamp with time zone").IsRequired();
            entity.Property(row => row.State).HasColumnName("state").HasColumnType("text").IsRequired().HasDefaultValueSql("'queued'");
            entity.Property(row => row.TraceParent).HasColumnName("trace_parent").HasColumnType("text").IsRequired();
            entity.HasKey("Id").HasName("runs_pkey");
            entity.HasAlternateKey("ReplayId", "DropDay").HasName("runs_replay_id_drop_day_key");
            entity.HasIndex(new[] { "State", "DueAt" }).HasDatabaseName("runs_claim").HasFilter("state = 'queued'");
        });

        modelBuilder.Entity<ReplayJobsRow>(entity =>
        {
            entity.ToTable("jobs", "run_control", table =>
            {
                table.HasCheckConstraint("jobs_state_check", "state IN ('ready','leased','succeeded','failed','blocked')");
                table.HasCheckConstraint("jobs_attempt_check", "attempt >= 0");
                table.HasCheckConstraint("jobs_check", "(state = 'leased') = (lease_until IS NOT NULL)");
                table.HasCheckConstraint("jobs_check1", "(state = 'succeeded') = (result IS NOT NULL)");
            });
            entity.Property(row => row.RunId).HasColumnName("run_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Stage).HasColumnName("stage").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Sequence).HasColumnName("sequence").HasColumnType("integer").IsRequired();
            entity.Property(row => row.State).HasColumnName("state").HasColumnType("text").IsRequired().HasDefaultValueSql("'ready'");
            entity.Property(row => row.AvailableAt).HasColumnName("available_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.Property(row => row.LeaseUntil).HasColumnName("lease_until").HasColumnType("timestamp with time zone").IsRequired(false);
            entity.Property(row => row.Attempt).HasColumnName("attempt").HasColumnType("integer").IsRequired().HasDefaultValueSql("0");
            entity.Property(row => row.Result).HasColumnName("result").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.Failure).HasColumnName("failure").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.FinishedAt).HasColumnName("finished_at").HasColumnType("timestamp with time zone").IsRequired(false);
            entity.HasKey("RunId", "Stage").HasName("jobs_pkey");
            entity.HasAlternateKey("RunId", "Sequence").HasName("jobs_run_id_sequence_key");
            entity.HasIndex(new[] { "State", "AvailableAt" }).HasDatabaseName("jobs_claim").HasFilter("state = 'ready'");
            entity.HasIndex(new[] { "LeaseUntil" }).HasDatabaseName("jobs_expiry").HasFilter("state = 'leased'");
        });

        modelBuilder.Entity<ReplayDependenciesRow>(entity =>
        {
            entity.ToTable("dependencies", "run_control", table =>
            {
                table.HasCheckConstraint("dependencies_prerequisite_check", "stage <> prerequisite");
            });
            entity.Property(row => row.RunId).HasColumnName("run_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Stage).HasColumnName("stage").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Prerequisite).HasColumnName("prerequisite").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.HasKey("RunId", "Stage", "Prerequisite").HasName("dependencies_pkey");
        });

        modelBuilder.Entity<ReplayAttemptsRow>(entity =>
        {
            entity.ToTable("attempts", "run_control");
            entity.Property(row => row.RunId).HasColumnName("run_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Stage).HasColumnName("stage").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Number).HasColumnName("number").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.StartedAt).HasColumnName("started_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.Property(row => row.EndedAt).HasColumnName("ended_at").HasColumnType("timestamp with time zone").IsRequired(false);
            entity.Property(row => row.Outcome).HasColumnName("outcome").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.TraceId).HasColumnName("trace_id").HasColumnType("text").IsRequired();
            entity.HasKey("RunId", "Stage", "Number").HasName("attempts_pkey");
        });

        modelBuilder.Entity<ReplayInteractionReceiptsRow>(entity =>
        {
            entity.ToTable("interaction_receipts", "run_control", table =>
            {
                table.HasCheckConstraint("interaction_receipts_kind_check", "kind IN ('question','upload','decision')");
                table.HasCheckConstraint("interaction_receipts_state_check", "state IN ('queued','applied','exported','failed','artifact_failed')");
                table.HasCheckConstraint("interaction_receipts_check", "(state IN ('failed','artifact_failed')) = (failure_code IS NOT NULL)");
                table.HasCheckConstraint("interaction_receipts_check1", "state <> 'exported' OR kind = 'question'");
                table.HasCheckConstraint("interaction_receipts_check2", "state <> 'artifact_failed' OR kind = 'question'");
            });
            entity.Property(row => row.RunId).HasColumnName("run_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.InputId).HasColumnName("input_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Kind).HasColumnName("kind").HasColumnType("text").IsRequired();
            entity.Property(row => row.State).HasColumnName("state").HasColumnType("text").IsRequired();
            entity.Property(row => row.JobId).HasColumnName("job_id").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.FailureCode).HasColumnName("failure_code").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.HasKey("RunId", "InputId").HasName("interaction_receipts_pkey");
        });

        modelBuilder.Entity<ReplayRestatementResultsRow>(entity =>
        {
            entity.ToTable("restatement_results", "run_control", table =>
            {
                table.HasCheckConstraint("restatement_results_check", "run_id <> original_run_id");
            });
            entity.Property(row => row.RunId).HasColumnName("run_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.OriginalRunId).HasColumnName("original_run_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ResultId).HasColumnName("result_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.OriginalSnapshotId).HasColumnName("original_snapshot_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.Reason).HasColumnName("reason").HasColumnType("text").IsRequired();
            entity.HasKey("RunId", "OriginalRunId").HasName("restatement_results_pkey");
        });

        modelBuilder.Entity<ReplayReplayDecisionHistoryRow>(entity =>
        {
            entity.ToTable("replay_decision_history", "run_control", table =>
            {
                table.HasCheckConstraint("replay_decision_history_business_day_check", "business_day>0");
                table.HasCheckConstraint("replay_decision_history_state_check", "jsonb_typeof(state)='object'");
            });
            entity.Property(row => row.ReplayId).HasColumnName("replay_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.InputId).HasColumnName("input_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.DecisionId).HasColumnName("decision_id").HasColumnType("uuid").IsRequired();
            entity.Property(row => row.BusinessDay).HasColumnName("business_day").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.GrantHash).HasColumnName("grant_hash").HasColumnType("text").IsRequired();
            entity.Property(row => row.State).HasColumnName("state").HasColumnType("jsonb").IsRequired();
            entity.HasKey("ReplayId", "InputId", "BusinessDay").HasName("replay_decision_history_pkey");
        });

        modelBuilder.Entity<ReplayReplayEffectAssessmentsRow>(entity =>
        {
            entity.ToTable("replay_effect_assessments", "run_control", table =>
            {
                table.HasCheckConstraint("replay_effect_assessments_status_check", "status IN ('too_early','insufficient_data','not_isolatable','improved','worsened','no_change')");
                table.HasCheckConstraint("replay_effect_assessments_assessment_check", "jsonb_typeof(assessment)='object'");
            });
            entity.Property(row => row.ReplayId).HasColumnName("replay_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.AssessmentId).HasColumnName("assessment_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.DecisionId).HasColumnName("decision_id").HasColumnType("uuid").IsRequired();
            entity.Property(row => row.ScopeId).HasColumnName("scope_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.ExecutionRef).HasColumnName("execution_ref").HasColumnType("text").IsRequired();
            entity.Property(row => row.SnapshotId).HasColumnName("snapshot_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.EvaluatedThrough).HasColumnName("evaluated_through").HasColumnType("date").IsRequired();
            entity.Property(row => row.Status).HasColumnName("status").HasColumnType("text").IsRequired();
            entity.Property(row => row.Assessment).HasColumnName("assessment").HasColumnType("jsonb").IsRequired();
            entity.HasKey("ReplayId", "AssessmentId").HasName("replay_effect_assessments_pkey");
        });

        modelBuilder.Entity<ReplayJobsRow>(entity =>
        {
            entity.HasOne<ReplayRunsRow>().WithMany()
                .HasForeignKey("RunId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("jobs_run_id_fkey");
        });

        modelBuilder.Entity<ReplayDependenciesRow>(entity =>
        {
            entity.HasOne<ReplayJobsRow>().WithMany()
                .HasForeignKey("RunId", "Stage")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("dependencies_run_id_stage_fkey");
            entity.HasOne<ReplayJobsRow>().WithMany()
                .HasForeignKey("RunId", "Prerequisite")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("dependencies_run_id_prerequisite_fkey");
        });

        modelBuilder.Entity<ReplayAttemptsRow>(entity =>
        {
            entity.HasOne<ReplayJobsRow>().WithMany()
                .HasForeignKey("RunId", "Stage")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("attempts_run_id_stage_fkey");
        });

        modelBuilder.Entity<ReplayInteractionReceiptsRow>(entity =>
        {
            entity.HasOne<ReplayRunsRow>().WithMany()
                .HasForeignKey("RunId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("interaction_receipts_run_id_fkey");
        });

        modelBuilder.Entity<ReplayRestatementResultsRow>(entity =>
        {
            entity.HasOne<ReplayRunsRow>().WithMany()
                .HasForeignKey("RunId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("restatement_results_run_id_fkey");
            entity.HasOne<ReplayRunsRow>().WithMany()
                .HasForeignKey("OriginalRunId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("restatement_results_original_run_id_fkey");
        });
    }
}
