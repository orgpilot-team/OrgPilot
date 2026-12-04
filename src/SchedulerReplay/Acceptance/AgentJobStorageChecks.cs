using Npgsql;

namespace OrgPilot.Acceptance;

// Storage-only acceptance: run as the migration owner and roll back all fixture rows.
internal static class AgentJobStorageChecks
{
    internal static async Task<int> RunAsync(string connection)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var transaction = await db.BeginTransactionAsync();

        await using var privileges = new NpgsqlCommand("""
            DO $check$
            BEGIN
                IF (SELECT count(*) FROM pg_roles WHERE rolname IN
                    ('orgpilot_api', 'orgpilot_worker', 'orgpilot_agent_runtime')) <> 3 THEN
                    RAISE EXCEPTION 'Expected product privilege roles are missing';
                END IF;
                IF EXISTS (
                    SELECT 1 FROM pg_roles
                    WHERE rolname IN ('orgpilot_api', 'orgpilot_worker', 'orgpilot_agent_runtime')
                        AND has_schema_privilege(oid, 'agent_jobs', 'USAGE,CREATE')
                ) OR EXISTS (
                    SELECT 1 FROM pg_roles r CROSS JOIN pg_class c
                    JOIN pg_namespace n ON n.oid = c.relnamespace
                    WHERE r.rolname IN ('orgpilot_api', 'orgpilot_worker', 'orgpilot_agent_runtime')
                        AND n.nspname = 'agent_jobs' AND c.relkind = 'r'
                        AND has_table_privilege(r.oid, c.oid, 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
                ) THEN
                    RAISE EXCEPTION 'Agent job storage unexpectedly permits direct application/runtime access';
                END IF;
            END
            $check$;
            """, db, transaction);
        await privileges.ExecuteNonQueryAsync();

        await using var constraints = new NpgsqlCommand("""
            DO $check$
            DECLARE
                job_a text := gen_random_uuid()::text;
                job_b text := gen_random_uuid()::text;
                lease_id uuid := gen_random_uuid();
                candidate_id text := gen_random_uuid()::text;
                current_time_at timestamptz := clock_timestamp();
            BEGIN
                INSERT INTO agent_jobs.jobs
                    (job_id, job_type, logical_key, input_context_ref, trusted_context, deadline_at, trace_id)
                VALUES
                    (job_a, 'AnalyzeSignal', job_a, 'fixture-context-a', '{}', current_time_at + interval '1 minute', 'fixture-trace'),
                    (job_b, 'WriteManagerReport', job_b, 'fixture-context-b', '{}', current_time_at + interval '1 minute', 'fixture-trace');

                IF EXISTS (SELECT 1 FROM agent_jobs.jobs WHERE job_id IN (job_a, job_b)
                    AND (state <> 'ready' OR plan_sealed_at IS NOT NULL OR run_id IS NOT NULL)) THEN
                    RAISE EXCEPTION 'New jobs do not start as unsealed ready work';
                END IF;

                INSERT INTO agent_jobs.dependencies (job_id, prerequisite_job_id, kind)
                VALUES (job_b, job_a, 'requires_completion');
                BEGIN
                    INSERT INTO agent_jobs.dependencies (job_id, prerequisite_job_id, kind)
                    VALUES (job_a, job_a, 'requires_success');
                    RAISE EXCEPTION 'Self dependency accepted';
                EXCEPTION WHEN check_violation THEN NULL;
                END;

                BEGIN
                    INSERT INTO agent_jobs.jobs
                        (job_id, job_type, logical_key, input_context_ref, trusted_context, deadline_at, trace_id)
                    VALUES (gen_random_uuid()::text, 'AnalyzeSignal', job_a, 'fixture-context', '{}',
                        current_time_at + interval '1 minute', 'fixture-trace');
                    RAISE EXCEPTION 'Duplicate logical key accepted';
                EXCEPTION WHEN unique_violation THEN NULL;
                END;

                BEGIN
                    UPDATE agent_jobs.jobs SET state = 'succeeded', finished_at = current_time_at
                    WHERE job_id = job_a;
                    RAISE EXCEPTION 'Success without accepted result accepted';
                EXCEPTION WHEN check_violation THEN NULL;
                END;

                INSERT INTO agent_jobs.attempts (job_id, attempt_number, lease_token, trace_id)
                VALUES (job_a, 1, lease_id, 'fixture-trace');
                UPDATE agent_jobs.jobs SET state = 'leased', plan_sealed_at = current_time_at,
                    attempt_number = 1, lease_token = lease_id, lease_until = current_time_at + interval '30 seconds'
                WHERE job_id = job_a;
                BEGIN
                    INSERT INTO agent_jobs.attempts (job_id, attempt_number, lease_token, trace_id)
                    VALUES (job_a, 2, gen_random_uuid(), 'fixture-trace');
                    RAISE EXCEPTION 'Two open attempts accepted';
                EXCEPTION WHEN unique_violation THEN NULL;
                END;

                INSERT INTO agent_jobs.candidates
                    (candidate_ref, job_id, attempt_number, candidate_kind, revision, input_context_ref, payload, payload_hash, trace_id)
                VALUES (candidate_id, job_a, 1, 'generation', 1, 'fixture-context-a', '{}', 'fixture-hash', 'fixture-trace');

                INSERT INTO agent_jobs.checkpoints
                    (checkpoint_id, job_id, attempt_number, sequence, graph_version, schema_version, input_context_ref, state)
                VALUES (gen_random_uuid()::text, job_a, 1, 1, 'fixture-graph', '1', 'fixture-context-a', '{}');
                BEGIN
                    INSERT INTO agent_jobs.checkpoints
                        (checkpoint_id, job_id, attempt_number, sequence, graph_version, schema_version, input_context_ref, state)
                    VALUES (gen_random_uuid()::text, job_b, 1, 1, 'fixture-graph', '1', 'fixture-context-b', '{}');
                    RAISE EXCEPTION 'Checkpoint accepted without a producing attempt';
                EXCEPTION WHEN foreign_key_violation THEN NULL;
                END;
            END
            $check$;
            SET CONSTRAINTS ALL IMMEDIATE;
            """, db, transaction);
        await constraints.ExecuteNonQueryAsync();
        await transaction.RollbackAsync();

        Console.WriteLine("PASS Agent Job storage starts without direct runtime/application grants");
        Console.WriteLine("PASS Agent Job storage enforces identity, state, dependency and attempt-reference constraints");
        return 2;
    }
}
