using Microsoft.EntityFrameworkCore;

namespace OrgPilot.BackendApi.Modules.IdentityAccess.Persistence.Models;

internal static class AccessSchemaMapping
{
    internal static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AccessWorkflowControlRow>(entity =>
        {
            entity.ToTable("workflow_control_projections", "scoped_evidence");
            entity.Property<string>("SnapshotId").HasColumnName("snapshot_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property<string>("ScopeId").HasColumnName("scope_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property<string>("Payload").HasColumnName("payload").HasColumnType("jsonb").IsRequired();
            entity.Property<string>("ContentHash").HasColumnName("content_hash").HasColumnType("text").IsRequired();
            entity.HasKey("SnapshotId", "ScopeId").HasName("workflow_control_projections_pkey");
            entity.HasOne<AccessProjectionsRow>().WithMany().HasForeignKey("SnapshotId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("workflow_control_projections_snapshot_id_fkey");
        });

        modelBuilder.Entity<AccessProjectionsRow>(entity =>
        {
            entity.ToTable("projections", "scoped_evidence");
            entity.Property(row => row.SnapshotId).HasColumnName("snapshot_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.PolicyVersion).HasColumnName("policy_version").HasColumnType("text").IsRequired();
            entity.Property(row => row.OrganizationVersion).HasColumnName("organization_version").HasColumnType("text").IsRequired();
            entity.Property(row => row.Cutoff).HasColumnName("cutoff").HasColumnType("date").IsRequired();
            entity.Property(row => row.Organization).HasColumnName("organization").HasColumnType("jsonb").IsRequired();
            entity.Property(row => row.ContentHash).HasColumnName("content_hash").HasColumnType("text").IsRequired();
            entity.HasKey("SnapshotId").HasName("projections_pkey");
            entity.HasAlternateKey("SnapshotId", "PolicyVersion", "OrganizationVersion").HasName("projections_snapshot_id_policy_version_organization_version_key");
        });

        modelBuilder.Entity<AccessRequestGrantsRow>(entity =>
        {
            entity.ToTable("request_grants", "scoped_evidence");
            entity.Property(row => row.BackendPid).HasColumnName("backend_pid").HasColumnType("integer").IsRequired().HasDefaultValueSql("pg_catalog.pg_backend_pid()");
            entity.Property(row => row.TransactionId).HasColumnName("transaction_id").HasColumnType("xid8").IsRequired().HasDefaultValueSql("pg_catalog.pg_current_xact_id()");
            entity.Property(row => row.SnapshotId).HasColumnName("snapshot_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.PolicyVersion).HasColumnName("policy_version").HasColumnType("text").IsRequired();
            entity.Property(row => row.OrganizationVersion).HasColumnName("organization_version").HasColumnType("text").IsRequired();
            entity.Property(row => row.ManagerId).HasColumnName("manager_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.Resource).HasColumnName("resource").HasColumnType("text").IsRequired();
            entity.Property(row => row.Purpose).HasColumnName("purpose").HasColumnType("text").IsRequired();
            entity.Property(row => row.ScopeId).HasColumnName("scope_id").HasColumnType("text").IsRequired();
            entity.HasKey("BackendPid", "TransactionId").HasName("request_grants_pkey");
        });

        modelBuilder.Entity<AccessMetricPointsRow>(entity =>
        {
            entity.ToTable("metric_points", "scoped_evidence", table =>
            {
                table.HasCheckConstraint("metric_points_resource_check", "resource IN ('metrics', 'sales-target', 'workload-totals')");
            });
            entity.Property(row => row.SnapshotId).HasColumnName("snapshot_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Resource).HasColumnName("resource").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ScopeId).HasColumnName("scope_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Period).HasColumnName("period").HasColumnType("date").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Measure).HasColumnName("measure").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Value).HasColumnName("value").HasColumnType("numeric").IsRequired();
            entity.Property(row => row.SourceQueryId).HasColumnName("source_query_id").HasColumnType("text").IsRequired(false);
            entity.HasKey("SnapshotId", "Resource", "ScopeId", "Period", "Measure").HasName("metric_points_pkey");
        });

        modelBuilder.Entity<AccessWorkflowStagesRow>(entity =>
        {
            entity.ToTable("workflow_stages", "scoped_evidence");
            entity.Property(row => row.SnapshotId).HasColumnName("snapshot_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ScopeId).HasColumnName("scope_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.WorkflowId).HasColumnName("workflow_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Stage).HasColumnName("stage").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Period).HasColumnName("period").HasColumnType("date").IsRequired();
            entity.Property(row => row.WithinSla).HasColumnName("within_sla").HasColumnType("integer").IsRequired(false);
            entity.Property(row => row.SlaPopulation).HasColumnName("sla_population").HasColumnType("integer").IsRequired(false);
            entity.Property(row => row.MedianHours).HasColumnName("median_hours").HasColumnType("numeric").IsRequired(false);
            entity.Property(row => row.Backlog).HasColumnName("backlog").HasColumnType("integer").IsRequired(false);
            entity.Property(row => row.Bottleneck).HasColumnName("bottleneck").HasColumnType("boolean").IsRequired();
            entity.HasKey("SnapshotId", "ScopeId", "WorkflowId", "Stage").HasName("workflow_stages_pkey");
        });

        modelBuilder.Entity<AccessMemberWorkloadRow>(entity =>
        {
            entity.ToTable("member_workload", "scoped_evidence", table =>
            {
                table.HasCheckConstraint("member_workload_open_tasks_check", "open_tasks >= 0");
            });
            entity.Property(row => row.SnapshotId).HasColumnName("snapshot_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ScopeId).HasColumnName("scope_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.MemberId).HasColumnName("member_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.OpenTasks).HasColumnName("open_tasks").HasColumnType("integer").IsRequired();
            entity.HasKey("SnapshotId", "ScopeId", "MemberId").HasName("member_workload_pkey");
        });

        modelBuilder.Entity<AccessReadReceiptsRow>(entity =>
        {
            entity.ToTable("read_receipts", "scoped_evidence", table =>
            {
                table.HasCheckConstraint("read_receipts_outcome_check", "outcome IN ('available', 'data_unavailable', 'refused_out_of_scope')");
                table.HasCheckConstraint("ad_hoc_receipt_complete", "(question_id IS NULL) = (validated_sql IS NULL)");
                table.HasCheckConstraint("read_receipts_agent_attempt_pair", "(agent_job_id IS NULL) = (agent_attempt_number IS NULL)");
            });
            entity.Property(row => row.QueryId).HasColumnName("query_id").HasColumnType("uuid").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ManagerId).HasColumnName("manager_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.SnapshotId).HasColumnName("snapshot_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.OrganizationVersion).HasColumnName("organization_version").HasColumnType("text").IsRequired();
            entity.Property(row => row.PolicyVersion).HasColumnName("policy_version").HasColumnType("text").IsRequired();
            entity.Property(row => row.Resource).HasColumnName("resource").HasColumnType("text").IsRequired();
            entity.Property(row => row.Purpose).HasColumnName("purpose").HasColumnType("text").IsRequired();
            entity.Property(row => row.ScopeId).HasColumnName("scope_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.Measure).HasColumnName("measure").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.Outcome).HasColumnName("outcome").HasColumnType("text").IsRequired();
            entity.Property(row => row.ResultHash).HasColumnName("result_hash").HasColumnType("text").IsRequired();
            entity.Property(row => row.TraceId).HasColumnName("trace_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.QuestionId).HasColumnName("question_id").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.ValidatedSql).HasColumnName("validated_sql").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.AgentJobId).HasColumnName("agent_job_id").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.AgentAttemptNumber).HasColumnName("agent_attempt_number").HasColumnType("integer").IsRequired(false);
            entity.HasKey("QueryId").HasName("read_receipts_pkey");
            entity.HasIndex(new[] { "AgentJobId", "AgentAttemptNumber" }).HasDatabaseName("read_receipts_agent_attempt").HasFilter("agent_job_id IS NOT NULL");
        });

        modelBuilder.Entity<AccessManagerBindingsRow>(entity =>
        {
            entity.ToTable("manager_bindings", "identity_access", table =>
            {
                table.HasCheckConstraint("manager_bindings_issuer_check", "length(issuer) BETWEEN 1 AND 512");
                table.HasCheckConstraint("manager_bindings_subject_check", "length(subject) BETWEEN 1 AND 255");
                table.HasCheckConstraint("manager_bindings_manager_id_check", "length(manager_id) BETWEEN 1 AND 100");
                table.HasCheckConstraint("manager_bindings_linked_by_check", "length(linked_by) BETWEEN 1 AND 255");
            });
            entity.Property(row => row.Issuer).HasColumnName("issuer").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Subject).HasColumnName("subject").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ManagerId).HasColumnName("manager_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.LinkedBy).HasColumnName("linked_by").HasColumnType("text").IsRequired();
            entity.Property(row => row.LinkedAt).HasColumnName("linked_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("transaction_timestamp()");
            entity.HasKey("Issuer", "Subject").HasName("manager_bindings_pkey");
        });

        modelBuilder.Entity<AccessMetricHistoryManifestsRow>(entity =>
        {
            entity.ToTable("metric_history_manifests", "scoped_evidence");
            entity.Property(row => row.SnapshotId).HasColumnName("snapshot_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ContentHash).HasColumnName("content_hash").HasColumnType("text").IsRequired();
            entity.HasKey("SnapshotId").HasName("metric_history_manifests_pkey");
        });

        modelBuilder.Entity<AccessMetricHistoryPointsRow>(entity =>
        {
            entity.ToTable("metric_history_points", "scoped_evidence", table =>
            {
                table.HasCheckConstraint("metric_history_points_dimension_type_check", "dimension_type IN ('', 'channel', 'category', 'city')");
                table.HasCheckConstraint("metric_history_points_check", "(dimension_type = '') = (dimension_value = '')");
            });
            entity.Property(row => row.SnapshotId).HasColumnName("snapshot_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ScopeId).HasColumnName("scope_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Period).HasColumnName("period").HasColumnType("date").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Measure).HasColumnName("measure").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.DimensionType).HasColumnName("dimension_type").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.DimensionValue).HasColumnName("dimension_value").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Value).HasColumnName("value").HasColumnType("numeric").IsRequired();
            entity.Property(row => row.SourceQueryId).HasColumnName("source_query_id").HasColumnType("text").IsRequired();
            entity.HasKey("SnapshotId", "ScopeId", "Measure", "Period", "DimensionType", "DimensionValue").HasName("metric_history_points_pkey");
        });

        modelBuilder.Entity<AccessCommandReceiptsRow>(entity =>
        {
            entity.ToTable("command_receipts", "scoped_evidence", table =>
            {
                table.HasCheckConstraint("command_receipts_command_kind_check", "command_kind IN ('manager-priority', 'kpi-threshold', 'organization-revision')");
                table.HasCheckConstraint("command_receipts_purpose_check", "purpose IN ('configure-management')");
                table.HasCheckConstraint("command_receipts_outcome_check", "outcome IN ('authorized', 'refused_out_of_scope')");
            });
            entity.Property(row => row.CommandRecordId).HasColumnName("command_record_id").HasColumnType("uuid").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ManagerId).HasColumnName("manager_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.SnapshotId).HasColumnName("snapshot_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.OrganizationVersion).HasColumnName("organization_version").HasColumnType("text").IsRequired();
            entity.Property(row => row.PolicyVersion).HasColumnName("policy_version").HasColumnType("text").IsRequired();
            entity.Property(row => row.CommandKind).HasColumnName("command_kind").HasColumnType("text").IsRequired();
            entity.Property(row => row.Purpose).HasColumnName("purpose").HasColumnType("text").IsRequired();
            entity.Property(row => row.ScopeId).HasColumnName("scope_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.ResourceId).HasColumnName("resource_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.Outcome).HasColumnName("outcome").HasColumnType("text").IsRequired();
            entity.Property(row => row.CommandId).HasColumnName("command_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.TraceId).HasColumnName("trace_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.RecordedAt).HasColumnName("recorded_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("now()");
            entity.HasKey("CommandRecordId").HasName("command_receipts_pkey");
            entity.HasIndex(new[] { "CommandId" }).HasDatabaseName("command_receipts_command");
            entity.HasIndex(new[] { "ManagerId", "RecordedAt" }).HasDatabaseName("command_receipts_manager").IsDescending(false, true);
        });

        modelBuilder.Entity<AccessAuditEventsRow>(entity =>
        {
            entity.ToTable("audit_events", "scoped_evidence", table =>
            {
                table.HasCheckConstraint("audit_events_event_kind_check", "event_kind IN ('evidence-read', 'command-decision', 'evidence-delivery')");
            });
            entity.Property(row => row.AuditEventId).HasColumnName("audit_event_id").HasColumnType("bigint").IsRequired().UseIdentityAlwaysColumn();
            entity.Property(row => row.EventKind).HasColumnName("event_kind").HasColumnType("text").IsRequired();
            entity.Property(row => row.ManagerId).HasColumnName("manager_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.SnapshotId).HasColumnName("snapshot_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.OrganizationVersion).HasColumnName("organization_version").HasColumnType("text").IsRequired();
            entity.Property(row => row.PolicyVersion).HasColumnName("policy_version").HasColumnType("text").IsRequired();
            entity.Property(row => row.Resource).HasColumnName("resource").HasColumnType("text").IsRequired();
            entity.Property(row => row.Purpose).HasColumnName("purpose").HasColumnType("text").IsRequired();
            entity.Property(row => row.ScopeId).HasColumnName("scope_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.Outcome).HasColumnName("outcome").HasColumnType("text").IsRequired();
            entity.Property(row => row.ResultHash).HasColumnName("result_hash").HasColumnType("text").IsRequired();
            entity.Property(row => row.CommandId).HasColumnName("command_id").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.QuestionId).HasColumnName("question_id").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.ValidatedSql).HasColumnName("validated_sql").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.TraceId).HasColumnName("trace_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.ParentTraceId).HasColumnName("parent_trace_id").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.RecordedAt).HasColumnName("recorded_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("now()");
            entity.HasKey("AuditEventId").HasName("audit_events_pkey");
            entity.HasIndex(new[] { "TraceId" }).HasDatabaseName("audit_events_trace");
            entity.HasIndex(new[] { "ManagerId", "RecordedAt" }).HasDatabaseName("audit_events_manager").IsDescending(false, true);
            entity.HasIndex(new[] { "SnapshotId", "EventKind" }).HasDatabaseName("audit_events_snapshot");
        });

        modelBuilder.Entity<AccessAgentJobs_AttemptsKeyRow>(entity =>
        {
            entity.ToTable("attempts", "agent_jobs", table =>
            {
                table.ExcludeFromMigrations();
            });
            entity.Property(row => row.JobId).HasColumnName("job_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.AttemptNumber).HasColumnName("attempt_number").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.HasKey("JobId", "AttemptNumber").HasName("attempts_pkey");
        });

        modelBuilder.Entity<AccessRequestGrantsRow>(entity =>
        {
            entity.HasOne<AccessProjectionsRow>().WithMany()
                .HasForeignKey("SnapshotId", "PolicyVersion", "OrganizationVersion")
                .HasPrincipalKey("SnapshotId", "PolicyVersion", "OrganizationVersion")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("request_grants_snapshot_id_policy_version_organization_ver_fkey");
        });

        modelBuilder.Entity<AccessMetricPointsRow>(entity =>
        {
            entity.HasOne<AccessProjectionsRow>().WithMany()
                .HasForeignKey("SnapshotId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("metric_points_snapshot_id_fkey");
        });

        modelBuilder.Entity<AccessWorkflowStagesRow>(entity =>
        {
            entity.HasOne<AccessProjectionsRow>().WithMany()
                .HasForeignKey("SnapshotId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("workflow_stages_snapshot_id_fkey");
        });

        modelBuilder.Entity<AccessMemberWorkloadRow>(entity =>
        {
            entity.HasOne<AccessProjectionsRow>().WithMany()
                .HasForeignKey("SnapshotId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("member_workload_snapshot_id_fkey");
        });

        modelBuilder.Entity<AccessReadReceiptsRow>(entity =>
        {
            entity.HasOne<AccessAgentJobs_AttemptsKeyRow>().WithMany()
                .HasForeignKey("AgentJobId", "AgentAttemptNumber")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("read_receipts_agent_attempt_fk");
        });

        modelBuilder.Entity<AccessMetricHistoryManifestsRow>(entity =>
        {
            entity.HasOne<AccessProjectionsRow>().WithMany()
                .HasForeignKey("SnapshotId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("metric_history_manifests_snapshot_id_fkey");
        });

        modelBuilder.Entity<AccessMetricHistoryPointsRow>(entity =>
        {
            entity.HasOne<AccessMetricHistoryManifestsRow>().WithMany()
                .HasForeignKey("SnapshotId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("metric_history_points_snapshot_id_fkey");
        });
    }
}
