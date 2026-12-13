using Microsoft.EntityFrameworkCore;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models;

internal static class AgentSchemaMapping
{
    internal static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AgentJobsRow>(entity =>
        {
            entity.ToTable("jobs", "agent_jobs", table =>
            {
                table.HasCheckConstraint("jobs_job_id_check", "btrim(job_id) <> ''");
                table.HasCheckConstraint("jobs_job_type_check", "btrim(job_type) <> ''");
                table.HasCheckConstraint("jobs_logical_key_check", "btrim(logical_key) <> ''");
                table.HasCheckConstraint("jobs_input_context_ref_check", "btrim(input_context_ref) <> ''");
                table.HasCheckConstraint("jobs_trusted_context_check", "jsonb_typeof(trusted_context) = 'object'");
                table.HasCheckConstraint("jobs_state_check", "state IN ('ready', 'leased', 'succeeded', 'failed', 'blocked')");
                table.HasCheckConstraint("jobs_attempt_number_check", "attempt_number >= 0");
                table.HasCheckConstraint("jobs_result_ref_check", "btrim(result_ref) <> ''");
                table.HasCheckConstraint("jobs_validation_receipt_ref_check", "btrim(validation_receipt_ref) <> ''");
                table.HasCheckConstraint("jobs_failure_code_check", "btrim(failure_code) <> ''");
                table.HasCheckConstraint("jobs_trace_id_check", "btrim(trace_id) <> ''");
                table.HasCheckConstraint("jobs_check", "(state = 'leased') = (lease_until IS NOT NULL AND lease_token IS NOT NULL)");
                table.HasCheckConstraint("jobs_check1", "(lease_until IS NULL) = (lease_token IS NULL)");
                table.HasCheckConstraint("jobs_check2", "lease_until IS NULL OR lease_until <= deadline_at");
                table.HasCheckConstraint("jobs_check3", "state NOT IN ('leased', 'succeeded') OR (attempt_number > 0 AND plan_sealed_at IS NOT NULL)");
                table.HasCheckConstraint("jobs_check4", "(state = 'succeeded') = (result_ref IS NOT NULL AND validation_receipt_ref IS NOT NULL)");
                table.HasCheckConstraint("jobs_check5", "(result_ref IS NULL) = (validation_receipt_ref IS NULL)");
                table.HasCheckConstraint("jobs_check6", "(state IN ('failed', 'blocked')) = (failure_code IS NOT NULL)");
                table.HasCheckConstraint("jobs_check7", "(state IN ('succeeded', 'failed', 'blocked')) = (finished_at IS NOT NULL)");
            });
            entity.Property(row => row.JobId).HasColumnName("job_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.JobType).HasColumnName("job_type").HasColumnType("text").IsRequired();
            entity.Property(row => row.RunId).HasColumnName("run_id").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.LogicalKey).HasColumnName("logical_key").HasColumnType("text").IsRequired();
            entity.Property(row => row.InputContextRef).HasColumnName("input_context_ref").HasColumnType("text").IsRequired();
            entity.Property(row => row.TrustedContext).HasColumnName("trusted_context").HasColumnType("jsonb").IsRequired();
            entity.Property(row => row.State).HasColumnName("state").HasColumnType("text").IsRequired().HasDefaultValueSql("'ready'");
            entity.Property(row => row.DeadlineAt).HasColumnName("deadline_at").HasColumnType("timestamp with time zone").IsRequired();
            entity.Property(row => row.AvailableAt).HasColumnName("available_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.Property(row => row.PlanSealedAt).HasColumnName("plan_sealed_at").HasColumnType("timestamp with time zone").IsRequired(false);
            entity.Property(row => row.LeaseUntil).HasColumnName("lease_until").HasColumnType("timestamp with time zone").IsRequired(false);
            entity.Property(row => row.LeaseToken).HasColumnName("lease_token").HasColumnType("uuid").IsRequired(false);
            entity.Property(row => row.AttemptNumber).HasColumnName("attempt_number").HasColumnType("integer").IsRequired().HasDefaultValueSql("0");
            entity.Property(row => row.ResultRef).HasColumnName("result_ref").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.ValidationReceiptRef).HasColumnName("validation_receipt_ref").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.FailureCode).HasColumnName("failure_code").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.TraceId).HasColumnName("trace_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.Property(row => row.FinishedAt).HasColumnName("finished_at").HasColumnType("timestamp with time zone").IsRequired(false);
            entity.HasKey("JobId").HasName("jobs_pkey");
            entity.HasAlternateKey("LogicalKey").HasName("jobs_logical_key_key");
            entity.HasIndex(new[] { "AvailableAt", "DeadlineAt", "JobId" }).HasDatabaseName("jobs_claim").HasFilter("state = 'ready' AND plan_sealed_at IS NOT NULL");
            entity.HasIndex(new[] { "LeaseUntil" }).HasDatabaseName("jobs_expiry").HasFilter("state = 'leased'");
            entity.HasIndex(new[] { "DeadlineAt" }).HasDatabaseName("jobs_deadline").HasFilter("state IN ('ready', 'leased')");
            entity.HasIndex(new[] { "RunId" }).HasDatabaseName("jobs_run").HasFilter("run_id IS NOT NULL");
        });

        modelBuilder.Entity<AgentDependenciesRow>(entity =>
        {
            entity.ToTable("dependencies", "agent_jobs", table =>
            {
                table.HasCheckConstraint("dependencies_kind_check", "kind IN ('requires_success', 'requires_completion')");
                table.HasCheckConstraint("dependencies_check", "job_id <> prerequisite_job_id");
            });
            entity.Property(row => row.JobId).HasColumnName("job_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.PrerequisiteJobId).HasColumnName("prerequisite_job_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Kind).HasColumnName("kind").HasColumnType("text").IsRequired();
            entity.HasKey("JobId", "PrerequisiteJobId").HasName("dependencies_pkey");
            entity.HasIndex(new[] { "PrerequisiteJobId" }).HasDatabaseName("dependencies_prerequisite");
        });

        modelBuilder.Entity<AgentAttemptsRow>(entity =>
        {
            entity.ToTable("attempts", "agent_jobs", table =>
            {
                table.HasCheckConstraint("attempts_attempt_number_check", "attempt_number > 0");
                table.HasCheckConstraint("attempts_outcome_check", "btrim(outcome) <> ''");
                table.HasCheckConstraint("attempts_trace_id_check", "btrim(trace_id) <> ''");
                table.HasCheckConstraint("attempts_check", "(ended_at IS NULL) = (outcome IS NULL)");
                table.HasCheckConstraint("attempts_check1", "ended_at IS NULL OR ended_at >= started_at");
            });
            entity.Property(row => row.JobId).HasColumnName("job_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.AttemptNumber).HasColumnName("attempt_number").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.LeaseToken).HasColumnName("lease_token").HasColumnType("uuid").IsRequired();
            entity.Property(row => row.StartedAt).HasColumnName("started_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.Property(row => row.EndedAt).HasColumnName("ended_at").HasColumnType("timestamp with time zone").IsRequired(false);
            entity.Property(row => row.Outcome).HasColumnName("outcome").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.TraceId).HasColumnName("trace_id").HasColumnType("text").IsRequired();
            entity.HasKey("JobId", "AttemptNumber").HasName("attempts_pkey");
            entity.HasAlternateKey("LeaseToken").HasName("attempts_lease_token_key");
            entity.HasAlternateKey("JobId", "AttemptNumber", "LeaseToken").HasName("attempts_job_id_attempt_number_lease_token_key");
            entity.HasIndex(new[] { "JobId" }).HasDatabaseName("attempts_open").IsUnique().HasFilter("ended_at IS NULL");
        });

        modelBuilder.Entity<AgentCheckpointsRow>(entity =>
        {
            entity.ToTable("checkpoints", "agent_jobs", table =>
            {
                table.HasCheckConstraint("checkpoints_checkpoint_id_check", "btrim(checkpoint_id) <> ''");
                table.HasCheckConstraint("checkpoints_sequence_check", "sequence > 0");
                table.HasCheckConstraint("checkpoints_graph_version_check", "btrim(graph_version) <> ''");
                table.HasCheckConstraint("checkpoints_schema_version_check", "btrim(schema_version) <> ''");
                table.HasCheckConstraint("checkpoints_input_context_ref_check", "btrim(input_context_ref) <> ''");
                table.HasCheckConstraint("checkpoints_state_check", "jsonb_typeof(state) = 'object'");
            });
            entity.Property(row => row.CheckpointId).HasColumnName("checkpoint_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.JobId).HasColumnName("job_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.AttemptNumber).HasColumnName("attempt_number").HasColumnType("integer").IsRequired();
            entity.Property(row => row.Sequence).HasColumnName("sequence").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.GraphVersion).HasColumnName("graph_version").HasColumnType("text").IsRequired();
            entity.Property(row => row.SchemaVersion).HasColumnName("schema_version").HasColumnType("text").IsRequired();
            entity.Property(row => row.InputContextRef).HasColumnName("input_context_ref").HasColumnType("text").IsRequired();
            entity.Property(row => row.State).HasColumnName("state").HasColumnType("jsonb").IsRequired();
            entity.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.HasKey("CheckpointId").HasName("checkpoints_pkey");
            entity.HasAlternateKey("JobId", "Sequence").HasName("checkpoints_job_id_sequence_key");
        });

        modelBuilder.Entity<AgentCandidatesRow>(entity =>
        {
            entity.ToTable("candidates", "agent_jobs", table =>
            {
                table.HasCheckConstraint("candidates_candidate_ref_check", "btrim(candidate_ref) <> ''");
                table.HasCheckConstraint("candidates_candidate_kind_check", "candidate_kind IN ('generation', 'review', 'correction')");
                table.HasCheckConstraint("candidates_revision_check", "revision > 0");
                table.HasCheckConstraint("candidates_input_context_ref_check", "btrim(input_context_ref) <> ''");
                table.HasCheckConstraint("candidates_payload_hash_check", "btrim(payload_hash) <> ''");
                table.HasCheckConstraint("candidates_trace_id_check", "btrim(trace_id) <> ''");
                table.HasCheckConstraint("candidates_check", "(candidate_kind = 'generation') = (predecessor_ref IS NULL)");
                table.HasCheckConstraint("candidates_check1", "predecessor_ref IS NULL OR predecessor_ref <> candidate_ref");
            });
            entity.Property(row => row.CandidateRef).HasColumnName("candidate_ref").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.JobId).HasColumnName("job_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.AttemptNumber).HasColumnName("attempt_number").HasColumnType("integer").IsRequired();
            entity.Property(row => row.CandidateKind).HasColumnName("candidate_kind").HasColumnType("text").IsRequired();
            entity.Property(row => row.Revision).HasColumnName("revision").HasColumnType("integer").IsRequired();
            entity.Property(row => row.PredecessorRef).HasColumnName("predecessor_ref").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.InputContextRef).HasColumnName("input_context_ref").HasColumnType("text").IsRequired();
            entity.Property(row => row.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
            entity.Property(row => row.PayloadHash).HasColumnName("payload_hash").HasColumnType("text").IsRequired();
            entity.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.Property(row => row.TraceId).HasColumnName("trace_id").HasColumnType("text").IsRequired();
            entity.HasKey("CandidateRef").HasName("candidates_pkey");
            entity.HasAlternateKey("JobId", "CandidateRef").HasName("candidates_job_id_candidate_ref_key");
            entity.HasAlternateKey("JobId", "Revision").HasName("candidates_job_id_revision_key");
        });

        modelBuilder.Entity<AgentModelCallsRow>(entity =>
        {
            entity.ToTable("model_calls", "agent_jobs", table =>
            {
                table.HasCheckConstraint("model_calls_step_key_check", "btrim(step_key) <> ''");
                table.HasCheckConstraint("model_calls_ordinal_check", "ordinal BETWEEN 1 AND 3");
                table.HasCheckConstraint("model_calls_request_hash_check", "request_hash ~ '^[0-9a-f]{64}$'");
                table.HasCheckConstraint("model_calls_provider_check", "btrim(provider) <> ''");
                table.HasCheckConstraint("model_calls_model_check", "btrim(model) <> ''");
                table.HasCheckConstraint("model_calls_input_bound_check", "input_bound > 0");
                table.HasCheckConstraint("model_calls_output_bound_check", "output_bound > 0");
                table.HasCheckConstraint("model_calls_input_rate_check", "input_rate BETWEEN 0 AND 1000000");
                table.HasCheckConstraint("model_calls_output_rate_check", "output_rate BETWEEN 0 AND 1000000");
                table.HasCheckConstraint("model_calls_reserved_usd_check", "reserved_usd >= 0");
                table.HasCheckConstraint("model_calls_charged_usd_check", "charged_usd >= 0");
                table.HasCheckConstraint("model_calls_input_tokens_check", "input_tokens >= 0");
                table.HasCheckConstraint("model_calls_output_tokens_check", "output_tokens >= 0");
                table.HasCheckConstraint("model_calls_state_check", "state IN ('reserved','succeeded','failed','unknown')");
                table.HasCheckConstraint("model_calls_latency_ms_check", "latency_ms >= 0");
                table.HasCheckConstraint("model_calls_check", "(input_tokens IS NULL) = (output_tokens IS NULL)");
                table.HasCheckConstraint("model_calls_check1", "(state = 'reserved') = (finished_at IS NULL)");
                table.HasCheckConstraint("model_calls_check2", "(state = 'succeeded') = (completion IS NOT NULL)");
                table.HasCheckConstraint("model_calls_check3", "(state IN ('failed','unknown')) = (failure_code IS NOT NULL)");
            });
            entity.Property(row => row.CallId).HasColumnName("call_id").HasColumnType("uuid").IsRequired().HasDefaultValueSql("gen_random_uuid()");
            entity.Property(row => row.RunId).HasColumnName("run_id").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.JobId).HasColumnName("job_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.AttemptNumber).HasColumnName("attempt_number").HasColumnType("integer").IsRequired();
            entity.Property(row => row.StepKey).HasColumnName("step_key").HasColumnType("text").IsRequired();
            entity.Property(row => row.Ordinal).HasColumnName("ordinal").HasColumnType("integer").IsRequired();
            entity.Property(row => row.RequestHash).HasColumnName("request_hash").HasColumnType("text").IsRequired();
            entity.Property(row => row.Provider).HasColumnName("provider").HasColumnType("text").IsRequired();
            entity.Property(row => row.Model).HasColumnName("model").HasColumnType("text").IsRequired();
            entity.Property(row => row.InputBound).HasColumnName("input_bound").HasColumnType("integer").IsRequired();
            entity.Property(row => row.OutputBound).HasColumnName("output_bound").HasColumnType("integer").IsRequired();
            entity.Property(row => row.InputRate).HasColumnName("input_rate").HasColumnType("numeric").IsRequired();
            entity.Property(row => row.OutputRate).HasColumnName("output_rate").HasColumnType("numeric").IsRequired();
            entity.Property(row => row.ReservedUsd).HasColumnName("reserved_usd").HasColumnType("numeric").IsRequired();
            entity.Property(row => row.ChargedUsd).HasColumnName("charged_usd").HasColumnType("numeric").IsRequired();
            entity.Property(row => row.InputTokens).HasColumnName("input_tokens").HasColumnType("integer").IsRequired(false);
            entity.Property(row => row.OutputTokens).HasColumnName("output_tokens").HasColumnType("integer").IsRequired(false);
            entity.Property(row => row.State).HasColumnName("state").HasColumnType("text").IsRequired();
            entity.Property(row => row.Retryable).HasColumnName("retryable").HasColumnType("boolean").IsRequired().HasDefaultValueSql("false");
            entity.Property(row => row.FailureCode).HasColumnName("failure_code").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.ResponseContent).HasColumnName("completion").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.LatencyMs).HasColumnName("latency_ms").HasColumnType("integer").IsRequired(false);
            entity.Property(row => row.TraceId).HasColumnName("trace_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.Property(row => row.FinishedAt).HasColumnName("finished_at").HasColumnType("timestamp with time zone").IsRequired(false);
            entity.HasKey("CallId").HasName("model_calls_pkey");
            entity.HasAlternateKey("JobId", "StepKey", "Ordinal").HasName("model_calls_job_id_step_key_ordinal_key");
            entity.HasIndex(new[] { "RunId" }).HasDatabaseName("model_calls_run");
            entity.HasIndex(row => row.CreatedAt).HasDatabaseName("model_calls_product_day")
                .HasFilter("run_id IS NULL");
        });

        modelBuilder.Entity<AgentModelBudgetPolicyRow>(entity =>
        {
            entity.ToTable("model_budget_policy", "agent_jobs", table =>
            {
                table.HasCheckConstraint("model_budget_policy_singleton", "id = 1");
                table.HasCheckConstraint("model_budget_policy_daily_usd", "daily_usd >= 0 AND daily_usd <= 5");
            });
            entity.HasKey(row => row.Id).HasName("model_budget_policy_pkey");
            entity.Property(row => row.Id).HasColumnName("id").HasColumnType("integer").ValueGeneratedNever();
            entity.Property(row => row.DailyUsd).HasColumnName("daily_usd").HasColumnType("numeric");
        });

        modelBuilder.Entity<AgentConversationSessionsRow>(entity =>
        {
            entity.ToTable("conversation_sessions", "agent_jobs", table =>
            {
                table.HasCheckConstraint("conversation_sessions_session_id_check", "length(session_id) BETWEEN 1 AND 500");
                table.HasCheckConstraint("conversation_sessions_manager_id_check", "length(manager_id) BETWEEN 1 AND 500");
                table.HasCheckConstraint("conversation_sessions_scope_id_check", "length(scope_id) BETWEEN 1 AND 500");
                table.HasCheckConstraint("conversation_sessions_scope_fingerprint_check", "length(scope_fingerprint) BETWEEN 1 AND 500");
                table.HasCheckConstraint("conversation_sessions_organization_version_check", "length(organization_version) BETWEEN 1 AND 500");
                table.HasCheckConstraint("conversation_sessions_policy_version_check", "length(policy_version) BETWEEN 1 AND 500");
            });
            entity.Property(row => row.SessionId).HasColumnName("session_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ManagerId).HasColumnName("manager_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ScopeId).HasColumnName("scope_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ScopeFingerprint).HasColumnName("scope_fingerprint").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.OrganizationVersion).HasColumnName("organization_version").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.PolicyVersion).HasColumnName("policy_version").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.HasKey("SessionId", "ManagerId", "ScopeId", "ScopeFingerprint", "OrganizationVersion", "PolicyVersion").HasName("conversation_sessions_pkey");
        });

        modelBuilder.Entity<AgentConversationTurnsRow>(entity =>
        {
            entity.ToTable("conversation_turns", "agent_jobs", table =>
            {
                table.HasCheckConstraint("conversation_turns_turn_id_check", "length(turn_id) BETWEEN 1 AND 500");
                table.HasCheckConstraint("conversation_turns_ordinal_check", "ordinal > 0");
                table.HasCheckConstraint("conversation_turns_validation_receipt_ref_check", "length(validation_receipt_ref) BETWEEN 1 AND 500");
                table.HasCheckConstraint("conversation_turns_role_check", "role IN ('manager','assistant')");
                table.HasCheckConstraint("conversation_turns_content_check", "length(content) BETWEEN 1 AND 16000");
            });
            entity.Property(row => row.SessionId).HasColumnName("session_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ManagerId).HasColumnName("manager_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ScopeId).HasColumnName("scope_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ScopeFingerprint).HasColumnName("scope_fingerprint").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.OrganizationVersion).HasColumnName("organization_version").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.PolicyVersion).HasColumnName("policy_version").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.TurnId).HasColumnName("turn_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.Ordinal).HasColumnName("ordinal").HasColumnType("bigint").IsRequired();
            entity.Property(row => row.ValidationReceiptRef).HasColumnName("validation_receipt_ref").HasColumnType("text").IsRequired();
            entity.Property(row => row.Role).HasColumnName("role").HasColumnType("text").IsRequired();
            entity.Property(row => row.Content).HasColumnName("content").HasColumnType("text").IsRequired();
            entity.Property(row => row.RecordedAt).HasColumnName("recorded_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.HasKey("SessionId", "ManagerId", "ScopeId", "ScopeFingerprint", "OrganizationVersion", "PolicyVersion", "TurnId").HasName("conversation_turns_pkey");
            entity.HasAlternateKey("SessionId", "ManagerId", "ScopeId", "ScopeFingerprint", "OrganizationVersion", "PolicyVersion", "Ordinal").HasName("conversation_turns_session_id_manager_id_scope_id_scope_fin_key");
        });

        modelBuilder.Entity<AgentQuestionAnswersRow>(entity =>
        {
            entity.ToTable("question_answers", "agent_jobs", table =>
            {
                table.HasCheckConstraint("question_answers_payload_check", "jsonb_typeof(payload) = 'object'");
                table.HasCheckConstraint("question_answers_check", "(query_id IS NULL) = (query_hash IS NULL)");
                table.HasCheckConstraint("question_answers_chart_bundle_check", "(chart_bundle_json IS NULL AND chart_bundle_hash IS NULL) OR (chart_bundle_json IS NOT NULL AND chart_bundle_hash IS NOT NULL AND jsonb_typeof(chart_bundle_json::jsonb) = 'object' AND chart_bundle_hash ~ '^[0-9a-f]{64}$')");
            });
            entity.Property(row => row.JobId).HasColumnName("job_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.AttemptNumber).HasColumnName("attempt_number").HasColumnType("integer").IsRequired();
            entity.Property(row => row.CandidateRef).HasColumnName("candidate_ref").HasColumnType("text").IsRequired();
            entity.Property(row => row.ReceiptRef).HasColumnName("receipt_ref").HasColumnType("text").IsRequired();
            entity.Property(row => row.QueryId).HasColumnName("query_id").HasColumnType("uuid").IsRequired(false);
            entity.Property(row => row.QueryHash).HasColumnName("query_hash").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
            entity.Property(row => row.TraceId).HasColumnName("trace_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.AcceptedAt).HasColumnName("accepted_at").HasColumnType("timestamp with time zone").IsRequired();
            entity.Property(row => row.ChartBundleJson).HasColumnName("chart_bundle_json").HasColumnType("text").IsRequired(false);
            entity.Property(row => row.ChartBundleHash).HasColumnName("chart_bundle_hash").HasColumnType("text").IsRequired(false);
            entity.HasKey("JobId").HasName("question_answers_pkey");
            entity.HasAlternateKey("ReceiptRef").HasName("question_answers_receipt_ref_key");
        });

        modelBuilder.Entity<AgentDocumentReceiptsRow>(entity =>
        {
            entity.ToTable("document_receipts", "agent_jobs", table =>
            {
                table.HasCheckConstraint("document_receipts_payload_check", "jsonb_typeof(payload) = 'object'");
            });
            entity.Property(row => row.ReceiptRef).HasColumnName("receipt_ref").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.ActorId).HasColumnName("actor_id").HasColumnType("text").IsRequired();
            entity.Property(row => row.RequestKey).HasColumnName("request_key").HasColumnType("text").IsRequired();
            entity.Property(row => row.RunKey).HasColumnName("run_key").HasColumnType("text").IsRequired();
            entity.Property(row => row.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
            entity.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.HasKey("ReceiptRef").HasName("document_receipts_pkey");
            entity.HasAlternateKey("ActorId", "RequestKey", "RunKey").HasName("document_receipts_actor_id_request_key_run_key_key");
        });

        modelBuilder.Entity<AgentDocumentResultsRow>(entity =>
        {
            entity.ToTable("document_results", "agent_jobs", table =>
            {
                table.HasCheckConstraint("document_results_payload_check", "jsonb_typeof(payload) = 'object'");
            });
            entity.Property(row => row.JobId).HasColumnName("job_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property(row => row.DocumentRef).HasColumnName("document_ref").HasColumnType("text").IsRequired();
            entity.Property(row => row.AttemptNumber).HasColumnName("attempt_number").HasColumnType("integer").IsRequired();
            entity.Property(row => row.CandidateRef).HasColumnName("candidate_ref").HasColumnType("text").IsRequired();
            entity.Property(row => row.ReceiptRef).HasColumnName("receipt_ref").HasColumnType("text").IsRequired();
            entity.Property(row => row.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
            entity.Property(row => row.AcceptedAt).HasColumnName("accepted_at").HasColumnType("timestamp with time zone").IsRequired();
            entity.HasKey("JobId").HasName("document_results_pkey");
            entity.HasAlternateKey("ReceiptRef").HasName("document_results_receipt_ref_key");
        });

        modelBuilder.Entity<AgentRunControlKeyRow>(entity =>
        {
            entity.ToTable("runs", "run_control", table =>
            {
                table.ExcludeFromMigrations();
            });
            entity.Property(row => row.Id).HasColumnName("id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.HasKey("Id").HasName("runs_pkey");
        });

        modelBuilder.Entity<AgentScopedEvidenceKeyRow>(entity =>
        {
            entity.ToTable("read_receipts", "scoped_evidence", table =>
            {
                table.ExcludeFromMigrations();
            });
            entity.Property(row => row.QueryId).HasColumnName("query_id").HasColumnType("uuid").IsRequired().ValueGeneratedNever();
            entity.HasKey("QueryId").HasName("read_receipts_pkey");
        });

        modelBuilder.Entity<AgentJobsRow>(entity =>
        {
            entity.HasOne<AgentRunControlKeyRow>().WithMany()
                .HasForeignKey("RunId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("jobs_run_id_fkey");
            // Deferrability remains enforced by the original PostgreSQL SQL migration.
            entity.HasOne<AgentAttemptsRow>().WithMany()
                .HasForeignKey("JobId", "AttemptNumber", "LeaseToken")
                .HasPrincipalKey("JobId", "AttemptNumber", "LeaseToken")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("jobs_current_attempt_fkey");
        });

        modelBuilder.Entity<AgentDependenciesRow>(entity =>
        {
            entity.HasOne<AgentJobsRow>().WithMany()
                .HasForeignKey("JobId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("dependencies_job_id_fkey");
            entity.HasOne<AgentJobsRow>().WithMany()
                .HasForeignKey("PrerequisiteJobId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("dependencies_prerequisite_job_id_fkey");
        });

        modelBuilder.Entity<AgentAttemptsRow>(entity =>
        {
            entity.HasOne<AgentJobsRow>().WithMany()
                .HasForeignKey("JobId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("attempts_job_id_fkey");
        });

        modelBuilder.Entity<AgentCheckpointsRow>(entity =>
        {
            entity.HasOne<AgentAttemptsRow>().WithMany()
                .HasForeignKey("JobId", "AttemptNumber")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("checkpoints_job_id_attempt_number_fkey");
        });

        modelBuilder.Entity<AgentCandidatesRow>(entity =>
        {
            entity.HasOne<AgentAttemptsRow>().WithMany()
                .HasForeignKey("JobId", "AttemptNumber")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("candidates_job_id_attempt_number_fkey");
            entity.HasOne<AgentCandidatesRow>().WithMany()
                .HasForeignKey("JobId", "PredecessorRef")
                .HasPrincipalKey("JobId", "CandidateRef")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("candidates_job_id_predecessor_ref_fkey");
        });

        modelBuilder.Entity<AgentModelCallsRow>(entity =>
        {
            entity.HasOne<AgentRunControlKeyRow>().WithMany()
                .HasForeignKey("RunId").IsRequired(false)
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("model_calls_run_id_fkey");
            entity.HasOne<AgentAttemptsRow>().WithMany()
                .HasForeignKey("JobId", "AttemptNumber")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("model_calls_job_id_attempt_number_fkey");
        });

        modelBuilder.Entity<AgentConversationTurnsRow>(entity =>
        {
            entity.HasOne<AgentConversationSessionsRow>().WithMany()
                .HasForeignKey("SessionId", "ManagerId", "ScopeId", "ScopeFingerprint", "OrganizationVersion", "PolicyVersion")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("conversation_turns_session_id_manager_id_scope_id_scope_fi_fkey");
        });

        modelBuilder.Entity<AgentQuestionAnswersRow>(entity =>
        {
            entity.HasOne<AgentJobsRow>().WithMany()
                .HasForeignKey("JobId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("question_answers_job_id_fkey");
            entity.HasOne<AgentScopedEvidenceKeyRow>().WithMany()
                .HasForeignKey("QueryId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("question_answers_query_id_fkey");
            entity.HasOne<AgentAttemptsRow>().WithMany()
                .HasForeignKey("JobId", "AttemptNumber")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("question_answers_job_id_attempt_number_fkey");
            entity.HasOne<AgentCandidatesRow>().WithMany()
                .HasForeignKey("JobId", "CandidateRef")
                .HasPrincipalKey("JobId", "CandidateRef")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("question_answers_job_id_candidate_ref_fkey");
        });

        modelBuilder.Entity<AgentDocumentResultsRow>(entity =>
        {
            entity.HasOne<AgentJobsRow>().WithMany()
                .HasForeignKey("JobId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("document_results_job_id_fkey");
            entity.HasOne<AgentDocumentReceiptsRow>().WithMany()
                .HasForeignKey("DocumentRef")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("document_results_document_ref_fkey");
            entity.HasOne<AgentAttemptsRow>().WithMany()
                .HasForeignKey("JobId", "AttemptNumber")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("document_results_job_id_attempt_number_fkey");
            entity.HasOne<AgentCandidatesRow>().WithMany()
                .HasForeignKey("JobId", "CandidateRef")
                .HasPrincipalKey("JobId", "CandidateRef")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("document_results_job_id_candidate_ref_fkey");
        });
    }
}
