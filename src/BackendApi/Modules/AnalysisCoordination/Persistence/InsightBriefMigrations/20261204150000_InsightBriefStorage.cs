using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261204150000_InsightBriefStorage")]
public sealed class InsightBriefStorage : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE SCHEMA report_analysis;
        REVOKE ALL ON SCHEMA report_analysis FROM PUBLIC;

        -- The actual model-visible projection is immutable and bound to its trusted provenance.
        -- Do not introduce a second authoritative business data store.
        CREATE TABLE report_analysis.input_contexts (
            context_ref text PRIMARY KEY CHECK (btrim(context_ref) <> ''),
            job_id text NOT NULL REFERENCES agent_jobs.jobs(job_id),
            revision int NOT NULL CHECK (revision > 0),
            input_json jsonb NOT NULL CHECK (jsonb_typeof(input_json) = 'object'),
            provenance jsonb NOT NULL CHECK (jsonb_typeof(provenance) = 'object'),
            context_hash text NOT NULL CHECK (context_hash ~ '^[0-9a-f]{64}$'),
            created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            UNIQUE (job_id, revision),
            UNIQUE (job_id, context_ref)
        );

        CREATE TABLE report_analysis.validation_receipts (
            receipt_id text PRIMARY KEY CHECK (btrim(receipt_id) <> ''),
            job_id text NOT NULL,
            attempt_number int NOT NULL,
            candidate_ref text NOT NULL,
            candidate_hash text NOT NULL CHECK (candidate_hash ~ '^[0-9a-f]{64}$'),
            input_context_ref text NOT NULL,
            validator_version text NOT NULL CHECK (btrim(validator_version) <> ''),
            deterministic_pass boolean NOT NULL,
            failed_rules jsonb NOT NULL CHECK (jsonb_typeof(failed_rules) = 'array'),
            semantic_status text NOT NULL CHECK (semantic_status IN ('pass','reject','unavailable','not-required','not-run')),
            semantic_reason text,
            review_candidate_ref text,
            review_call_id uuid REFERENCES agent_jobs.model_calls(call_id),
            findings jsonb NOT NULL CHECK (jsonb_typeof(findings) = 'array'),
            provenance jsonb NOT NULL CHECK (jsonb_typeof(provenance) = 'object'),
            status text NOT NULL CHECK (status IN ('accepted','rejected','needs-correction')),
            trace_id text NOT NULL CHECK (btrim(trace_id) <> ''),
            created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            FOREIGN KEY (job_id, attempt_number) REFERENCES agent_jobs.attempts(job_id, attempt_number),
            FOREIGN KEY (job_id, candidate_ref) REFERENCES agent_jobs.candidates(job_id, candidate_ref),
            FOREIGN KEY (job_id, review_candidate_ref) REFERENCES agent_jobs.candidates(job_id, candidate_ref),
            FOREIGN KEY (job_id, input_context_ref) REFERENCES report_analysis.input_contexts(job_id, context_ref),
            UNIQUE (job_id, receipt_id),
            CHECK (status <> 'accepted' OR (deterministic_pass AND failed_rules = '[]'::jsonb
                AND findings = '[]'::jsonb AND semantic_status IN ('pass','not-required'))),
            CHECK (semantic_status <> 'pass' OR (review_candidate_ref IS NOT NULL AND review_call_id IS NOT NULL)),
            CHECK (semantic_status <> 'not-required' OR (semantic_reason IS NOT NULL AND btrim(semantic_reason) <> ''))
        );

        CREATE TABLE report_analysis.insight_briefs (
            id text PRIMARY KEY CHECK (btrim(id) <> ''),
            result_id text NOT NULL,
            episode_id text NOT NULL,
            created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            UNIQUE (result_id, episode_id),
            FOREIGN KEY (result_id, episode_id) REFERENCES signals.occurrences("ResultId","EpisodeId")
        );

        CREATE TABLE report_analysis.analysis_blocks (
            id text PRIMARY KEY CHECK (btrim(id) <> ''),
            insight_brief_id text NOT NULL REFERENCES report_analysis.insight_briefs(id),
            scope_fingerprint text NOT NULL CHECK (btrim(scope_fingerprint) <> ''),
            policy_version text NOT NULL CHECK (btrim(policy_version) <> ''),
            input_context_ref text NOT NULL,
            contract_version text NOT NULL CHECK (btrim(contract_version) <> ''),
            analysis_output jsonb NOT NULL CHECK (jsonb_typeof(analysis_output) = 'object'),
            agent_job_ref text NOT NULL REFERENCES agent_jobs.jobs(job_id),
            validation_receipt_ref text NOT NULL UNIQUE,
            version int NOT NULL CHECK (version > 0),
            created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            UNIQUE (insight_brief_id, scope_fingerprint, version),
            FOREIGN KEY (agent_job_ref, input_context_ref)
                REFERENCES report_analysis.input_contexts(job_id, context_ref),
            FOREIGN KEY (agent_job_ref, validation_receipt_ref)
                REFERENCES report_analysis.validation_receipts(job_id, receipt_id)
        );
        CREATE INDEX blocks_context ON report_analysis.analysis_blocks (insight_brief_id, scope_fingerprint, policy_version);
        CREATE INDEX receipts_candidate ON report_analysis.validation_receipts (job_id, candidate_ref);
        REVOKE ALL ON ALL TABLES IN SCHEMA report_analysis FROM PUBLIC;

        -- No application/runtime write or read grant until the authorization and
        -- acceptance operation is implemented. These rows are not model-authorized.
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE report_analysis.analysis_blocks, report_analysis.insight_briefs,
            report_analysis.validation_receipts, report_analysis.input_contexts;
        DROP SCHEMA report_analysis;
        """);
}
