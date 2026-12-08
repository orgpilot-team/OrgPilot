using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Migrations;

[DbContext(typeof(AgentJobDbContext))]
[Migration("20261204130000_AgentJobArtifacts")]
public sealed class AgentJobArtifacts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- All operations lock/check the same current attempt as renew/fail.
        -- Artifact identity is job-local and immutable across retries.
        CREATE FUNCTION agent_jobs.save_checkpoint(p_job_id text, p_attempt int, p_token uuid,
            p_sequence bigint, p_graph_version text, p_schema_version text, p_state jsonb)
        RETURNS text LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE
            selected agent_jobs.jobs%ROWTYPE;
            prior agent_jobs.checkpoints%ROWTYPE;
            artifact_id text;
            next_sequence bigint;
        BEGIN
            selected := agent_jobs.current_attempt(p_job_id, p_attempt, p_token);
            IF selected.job_id IS NULL THEN RETURN NULL; END IF;
            IF p_sequence IS NULL OR p_sequence <= 0
                OR p_graph_version IS NULL OR btrim(p_graph_version) = ''
                OR p_schema_version IS NULL OR btrim(p_schema_version) = ''
                OR jsonb_typeof(p_state) IS DISTINCT FROM 'object' THEN
                RAISE EXCEPTION 'Invalid checkpoint' USING ERRCODE = '22023';
            END IF;
            SELECT c.* INTO prior FROM agent_jobs.checkpoints c
                WHERE c.job_id = selected.job_id AND c.sequence = p_sequence;
            IF FOUND THEN
                IF prior.graph_version IS DISTINCT FROM p_graph_version
                    OR prior.schema_version IS DISTINCT FROM p_schema_version
                    OR prior.input_context_ref IS DISTINCT FROM selected.input_context_ref
                    OR prior.state IS DISTINCT FROM p_state THEN
                    RAISE EXCEPTION 'Checkpoint identity conflict' USING ERRCODE = '22023';
                END IF;
                RETURN prior.checkpoint_id;
            END IF;
            SELECT coalesce(max(c.sequence), 0) + 1 INTO next_sequence
                FROM agent_jobs.checkpoints c WHERE c.job_id = selected.job_id;
            IF p_sequence <> next_sequence THEN
                RAISE EXCEPTION 'Checkpoint sequence must be contiguous' USING ERRCODE = '22023';
            END IF;
            artifact_id := selected.job_id || '/checkpoint/' || p_sequence::text;
            INSERT INTO agent_jobs.checkpoints (checkpoint_id, job_id, attempt_number, sequence,
                graph_version, schema_version, input_context_ref, state)
            VALUES (artifact_id, selected.job_id, p_attempt, p_sequence, p_graph_version,
                p_schema_version, selected.input_context_ref, p_state);
            IF selected.lease_until <= clock_timestamp() OR selected.deadline_at <= clock_timestamp() THEN
                RAISE EXCEPTION 'Agent lease expired during checkpoint write' USING ERRCODE = '55000';
            END IF;
            RETURN artifact_id;
        END
        $function$;

        CREATE FUNCTION agent_jobs.save_candidate(p_job_id text, p_attempt int, p_token uuid,
            p_revision int, p_kind text, p_predecessor_ref text, p_payload jsonb)
        RETURNS text LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE
            selected agent_jobs.jobs%ROWTYPE;
            prior agent_jobs.candidates%ROWTYPE;
            artifact_id text;
            next_revision int;
        BEGIN
            selected := agent_jobs.current_attempt(p_job_id, p_attempt, p_token);
            IF selected.job_id IS NULL THEN RETURN NULL; END IF;
            IF p_revision IS NULL OR p_revision <= 0 OR p_kind IS NULL
                OR p_kind NOT IN ('generation', 'review', 'correction')
                OR (p_kind = 'generation') <> (p_predecessor_ref IS NULL)
                OR p_payload IS NULL THEN
                RAISE EXCEPTION 'Invalid candidate' USING ERRCODE = '22023';
            END IF;
            SELECT c.* INTO prior FROM agent_jobs.candidates c
                WHERE c.job_id = selected.job_id AND c.revision = p_revision;
            IF FOUND THEN
                IF prior.candidate_kind IS DISTINCT FROM p_kind
                    OR prior.predecessor_ref IS DISTINCT FROM p_predecessor_ref
                    OR prior.input_context_ref IS DISTINCT FROM selected.input_context_ref
                    OR prior.payload IS DISTINCT FROM p_payload THEN
                    RAISE EXCEPTION 'Candidate identity conflict' USING ERRCODE = '22023';
                END IF;
                RETURN prior.candidate_ref;
            END IF;
            SELECT coalesce(max(c.revision), 0) + 1 INTO next_revision
                FROM agent_jobs.candidates c WHERE c.job_id = selected.job_id;
            IF p_revision <> next_revision OR (p_predecessor_ref IS NOT NULL AND NOT EXISTS (
                SELECT 1 FROM agent_jobs.candidates c WHERE c.job_id = selected.job_id
                    AND c.candidate_ref = p_predecessor_ref AND c.revision < p_revision
                    AND c.candidate_kind IN ('generation', 'correction')
            )) THEN
                RAISE EXCEPTION 'Invalid candidate revision or predecessor' USING ERRCODE = '22023';
            END IF;
            artifact_id := selected.job_id || '/candidate/' || p_revision::text;
            INSERT INTO agent_jobs.candidates (candidate_ref, job_id, attempt_number, candidate_kind,
                revision, predecessor_ref, input_context_ref, payload, payload_hash, trace_id)
            VALUES (artifact_id, selected.job_id, p_attempt, p_kind, p_revision, p_predecessor_ref,
                selected.input_context_ref, p_payload,
                encode(sha256(convert_to(p_payload::text, 'UTF8')), 'hex'), selected.trace_id);
            IF selected.lease_until <= clock_timestamp() OR selected.deadline_at <= clock_timestamp() THEN
                RAISE EXCEPTION 'Agent lease expired during candidate write' USING ERRCODE = '55000';
            END IF;
            RETURN artifact_id;
        END
        $function$;

        -- Return persisted artifacts only for the job and pinned context held by this attempt.
        -- Do not silently resume an older checkpoint when the latest version is incompatible.
        CREATE FUNCTION agent_jobs.load_checkpoint(p_job_id text, p_attempt int, p_token uuid)
        RETURNS TABLE (checkpoint_id text, attempt_number int, sequence bigint, graph_version text,
            schema_version text, input_context_ref text, state jsonb)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE selected agent_jobs.jobs%ROWTYPE;
        BEGIN
            selected := agent_jobs.current_attempt(p_job_id, p_attempt, p_token);
            IF selected.job_id IS NULL THEN RETURN; END IF;
            RETURN QUERY SELECT c.checkpoint_id, c.attempt_number, c.sequence, c.graph_version,
                c.schema_version, c.input_context_ref, c.state
                FROM agent_jobs.checkpoints c WHERE c.job_id = selected.job_id
                    AND c.input_context_ref = selected.input_context_ref
                ORDER BY c.sequence DESC LIMIT 1;
        END
        $function$;

        CREATE FUNCTION agent_jobs.load_candidates(p_job_id text, p_attempt int, p_token uuid)
        RETURNS TABLE (candidate_ref text, attempt_number int, candidate_kind text, revision int,
            predecessor_ref text, input_context_ref text, payload jsonb, payload_hash text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE selected agent_jobs.jobs%ROWTYPE;
        BEGIN
            selected := agent_jobs.current_attempt(p_job_id, p_attempt, p_token);
            IF selected.job_id IS NULL THEN RETURN; END IF;
            RETURN QUERY SELECT c.candidate_ref, c.attempt_number, c.candidate_kind, c.revision,
                c.predecessor_ref, c.input_context_ref, c.payload, c.payload_hash
                FROM agent_jobs.candidates c WHERE c.job_id = selected.job_id
                    AND c.input_context_ref = selected.input_context_ref
                ORDER BY c.revision;
        END
        $function$;

        REVOKE ALL ON FUNCTION agent_jobs.save_checkpoint(text, int, uuid, bigint, text, text, jsonb),
            agent_jobs.save_candidate(text, int, uuid, int, text, text, jsonb),
            agent_jobs.load_checkpoint(text, int, uuid), agent_jobs.load_candidates(text, int, uuid) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION agent_jobs.save_checkpoint(text, int, uuid, bigint, text, text, jsonb),
            agent_jobs.save_candidate(text, int, uuid, int, text, text, jsonb),
            agent_jobs.load_checkpoint(text, int, uuid), agent_jobs.load_candidates(text, int, uuid)
            TO orgpilot_agent_runtime;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION agent_jobs.load_candidates(text, int, uuid);
        DROP FUNCTION agent_jobs.load_checkpoint(text, int, uuid);
        DROP FUNCTION agent_jobs.save_candidate(text, int, uuid, int, text, text, jsonb);
        DROP FUNCTION agent_jobs.save_checkpoint(text, int, uuid, bigint, text, text, jsonb);
        """);
}
