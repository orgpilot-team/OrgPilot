using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261208091000_ReportSchemaModel")]
public sealed class ReportSchemaModel : Migration
{
    // Existing tables are adopted without executing schema DDL or changing data.
    protected override void Up(MigrationBuilder migrationBuilder) { }

    protected override void Down(MigrationBuilder migrationBuilder) { }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildBaseline(modelBuilder);

    internal static void BuildBaseline(ModelBuilder modelBuilder)
    {
        modelBuilder.HasAnnotation("ProductVersion", "10.0.11");
        modelBuilder.HasAnnotation("Relational:MaxIdentifierLength", 63);
        NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportInputContextsRow", entity =>
        {
            entity.ToTable("input_contexts", "report_analysis", table =>
            {
                table.HasCheckConstraint("input_contexts_context_ref_check", "btrim(context_ref) <> ''");
                table.HasCheckConstraint("input_contexts_revision_check", "revision > 0");
                table.HasCheckConstraint("input_contexts_input_json_check", "jsonb_typeof(input_json) = 'object'");
                table.HasCheckConstraint("input_contexts_provenance_check", "jsonb_typeof(provenance) = 'object'");
                table.HasCheckConstraint("input_contexts_context_hash_check", "context_hash ~ '^[0-9a-f]{64}$'");
            });
            entity.Property<string>("ContextRef").HasColumnName("context_ref").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property<string>("JobId").HasColumnName("job_id").HasColumnType("text").IsRequired();
            entity.Property<int>("Revision").HasColumnName("revision").HasColumnType("integer").IsRequired();
            entity.Property<string>("InputJson").HasColumnName("input_json").HasColumnType("jsonb").IsRequired();
            entity.Property<string>("Provenance").HasColumnName("provenance").HasColumnType("jsonb").IsRequired();
            entity.Property<string>("ContextHash").HasColumnName("context_hash").HasColumnType("text").IsRequired();
            entity.Property<DateTimeOffset>("CreatedAt").HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.HasKey("ContextRef").HasName("input_contexts_pkey");
            entity.HasAlternateKey("JobId", "Revision").HasName("input_contexts_job_id_revision_key");
            entity.HasAlternateKey("JobId", "ContextRef").HasName("input_contexts_job_id_context_ref_key");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportValidationReceiptsRow", entity =>
        {
            entity.ToTable("validation_receipts", "report_analysis", table =>
            {
                table.HasCheckConstraint("validation_receipts_receipt_id_check", "btrim(receipt_id) <> ''");
                table.HasCheckConstraint("validation_receipts_candidate_hash_check", "candidate_hash ~ '^[0-9a-f]{64}$'");
                table.HasCheckConstraint("validation_receipts_validator_version_check", "btrim(validator_version) <> ''");
                table.HasCheckConstraint("validation_receipts_failed_rules_check", "jsonb_typeof(failed_rules) = 'array'");
                table.HasCheckConstraint("validation_receipts_semantic_status_check", "semantic_status IN ('pass','reject','unavailable','not-required','not-run')");
                table.HasCheckConstraint("validation_receipts_findings_check", "jsonb_typeof(findings) = 'array'");
                table.HasCheckConstraint("validation_receipts_provenance_check", "jsonb_typeof(provenance) = 'object'");
                table.HasCheckConstraint("validation_receipts_status_check", "status IN ('accepted','rejected','needs-correction')");
                table.HasCheckConstraint("validation_receipts_trace_id_check", "btrim(trace_id) <> ''");
                table.HasCheckConstraint("validation_receipts_check", "status <> 'accepted' OR (deterministic_pass AND failed_rules = '[]'::jsonb AND findings = '[]'::jsonb AND semantic_status IN ('pass','not-required'))");
                table.HasCheckConstraint("validation_receipts_check1", "semantic_status <> 'pass' OR (review_candidate_ref IS NOT NULL AND review_call_id IS NOT NULL)");
                table.HasCheckConstraint("validation_receipts_check2", "semantic_status <> 'not-required' OR (semantic_reason IS NOT NULL AND btrim(semantic_reason) <> '')");
            });
            entity.Property<string>("ReceiptId").HasColumnName("receipt_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property<string>("JobId").HasColumnName("job_id").HasColumnType("text").IsRequired();
            entity.Property<int>("AttemptNumber").HasColumnName("attempt_number").HasColumnType("integer").IsRequired();
            entity.Property<string>("CandidateRef").HasColumnName("candidate_ref").HasColumnType("text").IsRequired();
            entity.Property<string>("CandidateHash").HasColumnName("candidate_hash").HasColumnType("text").IsRequired();
            entity.Property<string>("InputContextRef").HasColumnName("input_context_ref").HasColumnType("text").IsRequired();
            entity.Property<string>("ValidatorVersion").HasColumnName("validator_version").HasColumnType("text").IsRequired();
            entity.Property<bool>("DeterministicPass").HasColumnName("deterministic_pass").HasColumnType("boolean").IsRequired();
            entity.Property<string>("FailedRules").HasColumnName("failed_rules").HasColumnType("jsonb").IsRequired();
            entity.Property<string>("SemanticStatus").HasColumnName("semantic_status").HasColumnType("text").IsRequired();
            entity.Property<string>("SemanticReason").HasColumnName("semantic_reason").HasColumnType("text").IsRequired(false);
            entity.Property<string>("ReviewCandidateRef").HasColumnName("review_candidate_ref").HasColumnType("text").IsRequired(false);
            entity.Property<Guid?>("ReviewCallId").HasColumnName("review_call_id").HasColumnType("uuid").IsRequired(false);
            entity.Property<string>("Findings").HasColumnName("findings").HasColumnType("jsonb").IsRequired();
            entity.Property<string>("Provenance").HasColumnName("provenance").HasColumnType("jsonb").IsRequired();
            entity.Property<string>("Status").HasColumnName("status").HasColumnType("text").IsRequired();
            entity.Property<string>("TraceId").HasColumnName("trace_id").HasColumnType("text").IsRequired();
            entity.Property<DateTimeOffset>("CreatedAt").HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.HasKey("ReceiptId").HasName("validation_receipts_pkey");
            entity.HasAlternateKey("JobId", "ReceiptId").HasName("validation_receipts_job_id_receipt_id_key");
            entity.HasIndex(new[] { "JobId", "CandidateRef" }).HasDatabaseName("receipts_candidate");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportInsightBriefsRow", entity =>
        {
            entity.ToTable("insight_briefs", "report_analysis", table =>
            {
                table.HasCheckConstraint("insight_briefs_id_check", "btrim(id) <> ''");
            });
            entity.Property<string>("Id").HasColumnName("id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property<string>("ResultId").HasColumnName("result_id").HasColumnType("text").IsRequired();
            entity.Property<string>("EpisodeId").HasColumnName("episode_id").HasColumnType("text").IsRequired();
            entity.Property<DateTimeOffset>("CreatedAt").HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.HasKey("Id").HasName("insight_briefs_pkey");
            entity.HasAlternateKey("ResultId", "EpisodeId").HasName("insight_briefs_result_id_episode_id_key");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportAnalysisBlocksRow", entity =>
        {
            entity.ToTable("analysis_blocks", "report_analysis", table =>
            {
                table.HasCheckConstraint("analysis_blocks_id_check", "btrim(id) <> ''");
                table.HasCheckConstraint("analysis_blocks_scope_fingerprint_check", "btrim(scope_fingerprint) <> ''");
                table.HasCheckConstraint("analysis_blocks_policy_version_check", "btrim(policy_version) <> ''");
                table.HasCheckConstraint("analysis_blocks_contract_version_check", "btrim(contract_version) <> ''");
                table.HasCheckConstraint("analysis_blocks_analysis_output_check", "jsonb_typeof(analysis_output) = 'object'");
                table.HasCheckConstraint("analysis_blocks_version_check", "version > 0");
            });
            entity.Property<string>("Id").HasColumnName("id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property<string>("InsightBriefId").HasColumnName("insight_brief_id").HasColumnType("text").IsRequired();
            entity.Property<string>("ScopeFingerprint").HasColumnName("scope_fingerprint").HasColumnType("text").IsRequired();
            entity.Property<string>("PolicyVersion").HasColumnName("policy_version").HasColumnType("text").IsRequired();
            entity.Property<string>("InputContextRef").HasColumnName("input_context_ref").HasColumnType("text").IsRequired();
            entity.Property<string>("ContractVersion").HasColumnName("contract_version").HasColumnType("text").IsRequired();
            entity.Property<string>("AnalysisOutput").HasColumnName("analysis_output").HasColumnType("jsonb").IsRequired();
            entity.Property<string>("AgentJobRef").HasColumnName("agent_job_ref").HasColumnType("text").IsRequired();
            entity.Property<string>("ValidationReceiptRef").HasColumnName("validation_receipt_ref").HasColumnType("text").IsRequired();
            entity.Property<int>("Version").HasColumnName("version").HasColumnType("integer").IsRequired();
            entity.Property<DateTimeOffset>("CreatedAt").HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.HasKey("Id").HasName("analysis_blocks_pkey");
            entity.HasAlternateKey("ValidationReceiptRef").HasName("analysis_blocks_validation_receipt_ref_key");
            entity.HasAlternateKey("InsightBriefId", "ScopeFingerprint", "Version").HasName("analysis_blocks_insight_brief_id_scope_fingerprint_version_key");
            entity.HasIndex(new[] { "InsightBriefId", "ScopeFingerprint", "PolicyVersion" }).HasDatabaseName("blocks_context");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportEvidenceRequestsRow", entity =>
        {
            entity.ToTable("evidence_requests", "report_analysis", table =>
            {
                table.HasCheckConstraint("evidence_requests_ordinal_check", "ordinal > 0");
                table.HasCheckConstraint("evidence_requests_request_id_check", "btrim(request_id) <> ''");
                table.HasCheckConstraint("evidence_requests_request_hash_check", "request_hash ~ '^[0-9a-f]{64}$'");
                table.HasCheckConstraint("evidence_requests_maximum_requests_check", "maximum_requests > 0");
                table.HasCheckConstraint("evidence_requests_check", "ordinal <= maximum_requests");
                table.HasCheckConstraint("evidence_requests_request_json_check", "request_json IS NULL OR octet_length(request_json) <= 32768");
                table.HasCheckConstraint("evidence_requests_check1", "request_json IS NULL OR request_hash = encode(sha256(convert_to(request_json, 'UTF8')), 'hex')");
            });
            entity.Property<string>("JobId").HasColumnName("job_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property<int>("Ordinal").HasColumnName("ordinal").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.Property<string>("RequestId").HasColumnName("request_id").HasColumnType("text").IsRequired();
            entity.Property<int>("AttemptNumber").HasColumnName("attempt_number").HasColumnType("integer").IsRequired();
            entity.Property<string>("InputContextRef").HasColumnName("input_context_ref").HasColumnType("text").IsRequired();
            entity.Property<string>("RequestHash").HasColumnName("request_hash").HasColumnType("text").IsRequired();
            entity.Property<string>("RequestJson").HasColumnName("request_json").HasColumnType("text").IsRequired(false);
            entity.Property<int>("MaximumRequests").HasColumnName("maximum_requests").HasColumnType("integer").IsRequired();
            entity.Property<Guid>("AuthorizationReceipt").HasColumnName("authorization_receipt").HasColumnType("uuid").IsRequired();
            entity.Property<DateTimeOffset>("CreatedAt").HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.HasKey("JobId", "Ordinal").HasName("evidence_requests_pkey");
            entity.HasAlternateKey("RequestId").HasName("evidence_requests_request_id_key");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportEvidenceRequestResultsRow", entity =>
        {
            entity.ToTable("evidence_request_results", "report_analysis", table =>
            {
                table.HasCheckConstraint("evidence_request_results_result_json_check", "jsonb_typeof(result_json) = 'object'");
                table.HasCheckConstraint("evidence_request_results_provenance_check", "jsonb_typeof(provenance) = 'object'");
                table.HasCheckConstraint("evidence_request_results_result_hash_check", "result_hash ~ '^[0-9a-f]{64}$'");
            });
            entity.Property<string>("RequestId").HasColumnName("request_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property<string>("JobId").HasColumnName("job_id").HasColumnType("text").IsRequired();
            entity.Property<int>("AttemptNumber").HasColumnName("attempt_number").HasColumnType("integer").IsRequired();
            entity.Property<string>("ResultJson").HasColumnName("result_json").HasColumnType("jsonb").IsRequired();
            entity.Property<string>("Provenance").HasColumnName("provenance").HasColumnType("jsonb").IsRequired();
            entity.Property<Guid?>("ReadReceipt").HasColumnName("read_receipt").HasColumnType("uuid").IsRequired(false);
            entity.Property<string>("ResultHash").HasColumnName("result_hash").HasColumnType("text").IsRequired();
            entity.Property<DateTimeOffset>("CreatedAt").HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.HasKey("RequestId").HasName("evidence_request_results_pkey");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportExportReceiptsRow", entity =>
        {
            entity.ToTable("export_receipts", "submission", table =>
            {
                table.HasCheckConstraint("export_receipts_relative_path_check", "relative_path ~ '^(briefs/day_[0-9]{3,}/[^/]+|qa/[^/]+)\\.json$'");
                table.HasCheckConstraint("export_receipts_artifact_ref_check", "btrim(artifact_ref) <> ''");
                table.HasCheckConstraint("export_receipts_content_hash_check", "content_hash ~ '^[0-9a-f]{64}$'");
                table.HasCheckConstraint("export_receipts_trace_id_check", "btrim(trace_id) <> ''");
            });
            entity.Property<string>("RelativePath").HasColumnName("relative_path").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property<string>("ArtifactRef").HasColumnName("artifact_ref").HasColumnType("text").IsRequired();
            entity.Property<string>("ContentHash").HasColumnName("content_hash").HasColumnType("text").IsRequired();
            entity.Property<string>("TraceId").HasColumnName("trace_id").HasColumnType("text").IsRequired();
            entity.Property<DateTimeOffset?>("ExportedAt").HasColumnName("exported_at").HasColumnType("timestamp with time zone").IsRequired(false);
            entity.HasKey("RelativePath").HasName("export_receipts_pkey");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportWriterOutputsRow", entity =>
        {
            entity.ToTable("writer_outputs", "report_analysis", table =>
            {
                table.HasCheckConstraint("writer_outputs_narrative_check", "jsonb_typeof(narrative) = 'object'");
            });
            entity.Property<string>("JobId").HasColumnName("job_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property<string>("ResultRef").HasColumnName("result_ref").HasColumnType("text").IsRequired();
            entity.Property<string>("ReportId").HasColumnName("report_id").HasColumnType("text").IsRequired();
            entity.Property<string>("ValidationReceiptRef").HasColumnName("validation_receipt_ref").HasColumnType("text").IsRequired();
            entity.Property<string>("Narrative").HasColumnName("narrative").HasColumnType("jsonb").IsRequired();
            entity.Property<DateTimeOffset>("AcceptedAt").HasColumnName("accepted_at").HasColumnType("timestamp with time zone").IsRequired();
            entity.HasKey("JobId").HasName("writer_outputs_pkey");
            entity.HasAlternateKey("ResultRef").HasName("writer_outputs_result_ref_key");
            entity.HasAlternateKey("ValidationReceiptRef").HasName("writer_outputs_validation_receipt_ref_key");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportPublishedVersionsRow", entity =>
        {
            entity.ToTable("published_versions", "report_analysis", table =>
            {
                table.HasCheckConstraint("published_versions_report_day_check", "report_day > 0");
                table.HasCheckConstraint("published_versions_version_kind_check", "version_kind IN ('as_reported','restated')");
                table.HasCheckConstraint("published_versions_payload_json_check", "jsonb_typeof(payload_json::jsonb) = 'object'");
                table.HasCheckConstraint("published_versions_content_hash_check", "content_hash ~ '^[0-9a-f]{64}$'");
                table.HasCheckConstraint("published_versions_trace_id_check", "trace_id ~ '^[0-9a-f]{32}$'");
                table.HasCheckConstraint("published_versions_check", "(version_kind = 'as_reported') = (predecessor_ref IS NULL)");
                table.HasCheckConstraint("restatement_lineage_required", "(version_kind='restated') = (original_ref IS NOT NULL AND restatement_reason IS NOT NULL)");
            });
            entity.Property<string>("VersionRef").HasColumnName("version_ref").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property<string>("ReplayId").HasColumnName("replay_id").HasColumnType("text").IsRequired();
            entity.Property<string>("RunId").HasColumnName("run_id").HasColumnType("text").IsRequired();
            entity.Property<string>("ReportId").HasColumnName("report_id").HasColumnType("text").IsRequired();
            entity.Property<int>("ReportDay").HasColumnName("report_day").HasColumnType("integer").IsRequired();
            entity.Property<string>("ManagerId").HasColumnName("manager_id").HasColumnType("text").IsRequired();
            entity.Property<string>("ScopeId").HasColumnName("scope_id").HasColumnType("text").IsRequired();
            entity.Property<string>("SnapshotId").HasColumnName("snapshot_id").HasColumnType("text").IsRequired();
            entity.Property<string>("OrganizationVersion").HasColumnName("organization_version").HasColumnType("text").IsRequired();
            entity.Property<string>("PolicyVersion").HasColumnName("policy_version").HasColumnType("text").IsRequired();
            entity.Property<string>("ConfigurationVersion").HasColumnName("configuration_version").HasColumnType("text").IsRequired();
            entity.Property<string>("VersionKind").HasColumnName("version_kind").HasColumnType("text").IsRequired();
            entity.Property<string>("PredecessorRef").HasColumnName("predecessor_ref").HasColumnType("text").IsRequired(false);
            entity.Property<string>("ValidationReceiptRef").HasColumnName("validation_receipt_ref").HasColumnType("text").IsRequired();
            entity.Property<string>("PayloadJson").HasColumnName("payload_json").HasColumnType("text").IsRequired();
            entity.Property<string>("ContentHash").HasColumnName("content_hash").HasColumnType("text").IsRequired();
            entity.Property<string>("TraceId").HasColumnName("trace_id").HasColumnType("text").IsRequired();
            entity.Property<DateTimeOffset>("PublishedAt").HasColumnName("published_at").HasColumnType("timestamp with time zone").IsRequired().HasDefaultValueSql("clock_timestamp()");
            entity.Property<string>("OriginalRef").HasColumnName("original_ref").HasColumnType("text").IsRequired(false);
            entity.Property<string>("RestatementReason").HasColumnName("restatement_reason").HasColumnType("text").IsRequired(false);
            entity.HasKey("VersionRef").HasName("published_versions_pkey");
            entity.HasAlternateKey("ValidationReceiptRef").HasName("published_versions_validation_receipt_ref_key");
            entity.HasAlternateKey("ReplayId", "ReportDay", "ManagerId", "SnapshotId").HasName("published_versions_replay_id_report_day_manager_id_snapshot_key");
            entity.HasIndex(new[] { "ReplayId", "ReportDay", "ManagerId" }).HasDatabaseName("one_original_report_version").IsUnique().HasFilter("version_kind = 'as_reported'");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportAgentJobs_JobsKeyRow", entity =>
        {
            entity.ToTable("jobs", "agent_jobs", table =>
            {
                table.ExcludeFromMigrations();
            });
            entity.Property<string>("JobId").HasColumnName("job_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.HasKey("JobId").HasName("jobs_pkey");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportAgentJobs_ModelCallsKeyRow", entity =>
        {
            entity.ToTable("model_calls", "agent_jobs", table =>
            {
                table.ExcludeFromMigrations();
            });
            entity.Property<Guid>("CallId").HasColumnName("call_id").HasColumnType("uuid").IsRequired().ValueGeneratedNever();
            entity.HasKey("CallId").HasName("model_calls_pkey");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportAgentJobs_AttemptsKeyRow", entity =>
        {
            entity.ToTable("attempts", "agent_jobs", table =>
            {
                table.ExcludeFromMigrations();
            });
            entity.Property<string>("JobId").HasColumnName("job_id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property<int>("AttemptNumber").HasColumnName("attempt_number").HasColumnType("integer").IsRequired().ValueGeneratedNever();
            entity.HasKey("JobId", "AttemptNumber").HasName("attempts_pkey");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportAgentJobs_CandidatesKeyRow", entity =>
        {
            entity.ToTable("candidates", "agent_jobs", table =>
            {
                table.ExcludeFromMigrations();
            });
            entity.Property<string>("JobId").HasColumnName("job_id").HasColumnType("text").IsRequired();
            entity.Property<string>("CandidateRef").HasColumnName("candidate_ref").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.HasKey("CandidateRef").HasName("candidates_pkey");
            entity.HasAlternateKey("JobId", "CandidateRef").HasName("candidates_job_id_candidate_ref_key");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportSignals_OccurrencesKeyRow", entity =>
        {
            entity.ToTable("occurrences", "signals", table =>
            {
                table.ExcludeFromMigrations();
            });
            entity.Property<string>("ResultId").HasColumnName("ResultId").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.Property<string>("EpisodeId").HasColumnName("EpisodeId").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.HasKey("ResultId", "EpisodeId").HasName("occurrences_pkey");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportScopedEvidence_ReadReceiptsKeyRow", entity =>
        {
            entity.ToTable("read_receipts", "scoped_evidence", table =>
            {
                table.ExcludeFromMigrations();
            });
            entity.Property<Guid>("QueryId").HasColumnName("query_id").HasColumnType("uuid").IsRequired().ValueGeneratedNever();
            entity.HasKey("QueryId").HasName("read_receipts_pkey");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportRunControl_RunsKeyRow", entity =>
        {
            entity.ToTable("runs", "run_control", table =>
            {
                table.ExcludeFromMigrations();
            });
            entity.Property<string>("Id").HasColumnName("id").HasColumnType("text").IsRequired().ValueGeneratedNever();
            entity.HasKey("Id").HasName("runs_pkey");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportInputContextsRow", entity =>
        {
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportAgentJobs_JobsKeyRow", null).WithMany()
                .HasForeignKey("JobId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("input_contexts_job_id_fkey");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportValidationReceiptsRow", entity =>
        {
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportAgentJobs_ModelCallsKeyRow", null).WithMany()
                .HasForeignKey("ReviewCallId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("validation_receipts_review_call_id_fkey");
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportAgentJobs_AttemptsKeyRow", null).WithMany()
                .HasForeignKey("JobId", "AttemptNumber")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("validation_receipts_job_id_attempt_number_fkey");
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportAgentJobs_CandidatesKeyRow", null).WithMany()
                .HasForeignKey("JobId", "CandidateRef")
                .HasPrincipalKey("JobId", "CandidateRef")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("validation_receipts_job_id_candidate_ref_fkey");
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportAgentJobs_CandidatesKeyRow", null).WithMany()
                .HasForeignKey("JobId", "ReviewCandidateRef")
                .HasPrincipalKey("JobId", "CandidateRef")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("validation_receipts_job_id_review_candidate_ref_fkey");
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportInputContextsRow", null).WithMany()
                .HasForeignKey("JobId", "InputContextRef")
                .HasPrincipalKey("JobId", "ContextRef")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("validation_receipts_job_id_input_context_ref_fkey");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportInsightBriefsRow", entity =>
        {
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportSignals_OccurrencesKeyRow", null).WithMany()
                .HasForeignKey("ResultId", "EpisodeId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("insight_briefs_result_id_episode_id_fkey");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportAnalysisBlocksRow", entity =>
        {
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportInsightBriefsRow", null).WithMany()
                .HasForeignKey("InsightBriefId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("analysis_blocks_insight_brief_id_fkey");
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportAgentJobs_JobsKeyRow", null).WithMany()
                .HasForeignKey("AgentJobRef")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("analysis_blocks_agent_job_ref_fkey");
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportInputContextsRow", null).WithMany()
                .HasForeignKey("AgentJobRef", "InputContextRef")
                .HasPrincipalKey("JobId", "ContextRef")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("analysis_blocks_agent_job_ref_input_context_ref_fkey");
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportValidationReceiptsRow", null).WithMany()
                .HasForeignKey("AgentJobRef", "ValidationReceiptRef")
                .HasPrincipalKey("JobId", "ReceiptId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("analysis_blocks_agent_job_ref_validation_receipt_ref_fkey");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportEvidenceRequestsRow", entity =>
        {
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportScopedEvidence_ReadReceiptsKeyRow", null).WithMany()
                .HasForeignKey("AuthorizationReceipt")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("evidence_requests_authorization_receipt_fkey");
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportAgentJobs_AttemptsKeyRow", null).WithMany()
                .HasForeignKey("JobId", "AttemptNumber")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("evidence_requests_job_id_attempt_number_fkey");
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportInputContextsRow", null).WithMany()
                .HasForeignKey("JobId", "InputContextRef")
                .HasPrincipalKey("JobId", "ContextRef")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("evidence_requests_job_id_input_context_ref_fkey");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportEvidenceRequestResultsRow", entity =>
        {
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportEvidenceRequestsRow", null).WithMany()
                .HasForeignKey("RequestId")
                .HasPrincipalKey("RequestId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("evidence_request_results_request_id_fkey");
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportScopedEvidence_ReadReceiptsKeyRow", null).WithMany()
                .HasForeignKey("ReadReceipt")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("evidence_request_results_read_receipt_fkey");
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportAgentJobs_AttemptsKeyRow", null).WithMany()
                .HasForeignKey("JobId", "AttemptNumber")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("evidence_request_results_job_id_attempt_number_fkey");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportWriterOutputsRow", entity =>
        {
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportAgentJobs_JobsKeyRow", null).WithMany()
                .HasForeignKey("JobId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("writer_outputs_job_id_fkey");
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportValidationReceiptsRow", null).WithMany()
                .HasForeignKey("JobId", "ValidationReceiptRef")
                .HasPrincipalKey("JobId", "ReceiptId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("writer_outputs_job_id_validation_receipt_ref_fkey");
        });

        modelBuilder.Entity("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportPublishedVersionsRow", entity =>
        {
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportRunControl_RunsKeyRow", null).WithMany()
                .HasForeignKey("RunId")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("published_versions_run_id_fkey");
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportPublishedVersionsRow", null).WithMany()
                .HasForeignKey("PredecessorRef")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("published_versions_predecessor_ref_fkey");
            entity.HasOne("OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models.ReportPublishedVersionsRow", null).WithMany()
                .HasForeignKey("OriginalRef")
                .OnDelete(DeleteBehavior.NoAction).HasConstraintName("published_versions_original_ref_fkey");
        });
    }
}
