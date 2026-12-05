using Npgsql;

namespace OrgPilot.Acceptance;

internal static class AgentJobArtifactChecks
{
    internal static async Task<int> RunAsync(string connection)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var transaction = await db.BeginTransactionAsync();
        await using var command = new NpgsqlCommand("""
            DO $check$
            DECLARE
                a text := gen_random_uuid()::text;
                b text := gen_random_uuid()::text;
                deadline timestamptz := clock_timestamp() + interval '1 minute';
                metadata jsonb := '{"actor_id":"fixture","scope_fingerprint":"fixture"}';
                claimed record;
                token_a uuid;
                token_b uuid;
                checkpoint_a text;
                candidate_a text;
                recovered record;
            BEGIN
                PERFORM agent_jobs.enqueue(a, a, NULL, a, 'context-a', metadata, deadline, 'trace', '[]');
                PERFORM agent_jobs.enqueue(b, b, NULL, b, 'context-b', metadata, deadline, 'trace', '[]');
                SELECT * INTO STRICT claimed FROM agent_jobs.claim(ARRAY[a]);
                token_a := claimed.lease_token;
                SELECT * INTO STRICT claimed FROM agent_jobs.claim(ARRAY[b]);
                token_b := claimed.lease_token;

                candidate_a := agent_jobs.save_candidate(a, 1, token_a, 1, 'generation', NULL, '{"cause":"fixture"}');
                checkpoint_a := agent_jobs.save_checkpoint(a, 1, token_a, 1, 'graph-v1', '1',
                    jsonb_build_object('candidate_ref', candidate_a, 'phase', 'generated'));
                IF candidate_a IS NULL OR checkpoint_a IS NULL
                    OR candidate_a IS DISTINCT FROM agent_jobs.save_candidate(a, 1, token_a, 1, 'generation',
                        NULL, '{"cause":"fixture"}')
                    OR EXISTS (SELECT 1 FROM agent_jobs.load_checkpoint(a, 1, token_b))
                    OR EXISTS (SELECT 1 FROM agent_jobs.load_candidates(a, 1, token_b))
                    OR agent_jobs.save_checkpoint(a, 1, token_b, 2, 'graph-v1', '1', '{}') IS NOT NULL
                    OR agent_jobs.save_candidate(a, 1, token_b, 2, 'generation', NULL, '{}') IS NOT NULL THEN
                    RAISE EXCEPTION 'Artifact identity or cross-job isolation failed';
                END IF;
                BEGIN
                    PERFORM agent_jobs.save_candidate(a, 1, token_a, 1, 'generation', NULL, '{"cause":"changed"}');
                    RAISE EXCEPTION 'Immutable candidate replaced';
                EXCEPTION WHEN invalid_parameter_value THEN NULL;
                END;
                BEGIN
                    PERFORM agent_jobs.save_checkpoint(a, 1, token_a, 1, 'graph-v1', '1', '{}');
                    RAISE EXCEPTION 'Immutable checkpoint replaced';
                EXCEPTION WHEN invalid_parameter_value THEN NULL;
                END;
                BEGIN
                    PERFORM agent_jobs.save_candidate(b, 1, token_b, 1, 'review', candidate_a, '{}');
                    RAISE EXCEPTION 'Cross-job predecessor accepted';
                EXCEPTION WHEN invalid_parameter_value THEN NULL;
                END;
                BEGIN
                    PERFORM agent_jobs.save_checkpoint(a, 1, token_a, 3, 'graph-v1', '1', '{}');
                    RAISE EXCEPTION 'Checkpoint sequence gap accepted';
                EXCEPTION WHEN invalid_parameter_value THEN NULL;
                END;

                UPDATE agent_jobs.jobs SET lease_until = clock_timestamp() - interval '3 seconds' WHERE job_id = a;
                IF agent_jobs.save_candidate(a, 1, token_a, 2, 'review', candidate_a, '{}') IS NOT NULL
                    OR EXISTS (SELECT 1 FROM agent_jobs.load_checkpoint(a, 1, token_a)) THEN
                    RAISE EXCEPTION 'Expired attempt still has artifact access';
                END IF;
                PERFORM agent_jobs.reconcile();
                SELECT * INTO STRICT claimed FROM agent_jobs.claim(ARRAY[a]);
                SELECT * INTO STRICT recovered FROM agent_jobs.load_checkpoint(a, 2, claimed.lease_token);
                IF recovered.checkpoint_id <> checkpoint_a OR recovered.attempt_number <> 1
                    OR recovered.input_context_ref <> 'context-a'
                    OR recovered.state->>'candidate_ref' <> candidate_a THEN
                    RAISE EXCEPTION 'Committed checkpoint not recovered';
                END IF;
                SELECT * INTO STRICT recovered FROM agent_jobs.load_candidates(a, 2, claimed.lease_token);
                IF recovered.candidate_ref <> candidate_a OR recovered.attempt_number <> 1
                    OR recovered.payload <> '{"cause":"fixture"}'::jsonb
                    OR recovered.payload_hash <> encode(sha256(convert_to(recovered.payload::text, 'UTF8')), 'hex')
                    OR EXISTS (SELECT 1 FROM agent_jobs.load_candidates(a, 1, token_a))
                    OR agent_jobs.save_checkpoint(a, 1, token_a, 2, 'graph-v1', '1', '{}') IS NOT NULL THEN
                    RAISE EXCEPTION 'Candidate recovery or attempt fencing failed';
                END IF;
                IF agent_jobs.save_candidate(a, 2, claimed.lease_token, 2, 'review', candidate_a,
                    '{"verdict":"fixture"}') IS NULL
                    OR agent_jobs.save_checkpoint(a, 2, claimed.lease_token, 2, 'graph-v1', '1',
                        '{"phase":"reviewed"}') IS NULL THEN
                    RAISE EXCEPTION 'Current recovered attempt cannot append';
                END IF;
                IF (SELECT state FROM agent_jobs.jobs WHERE job_id = a) <> 'leased' THEN
                    RAISE EXCEPTION 'Candidate persistence must not accept a job';
                END IF;
                IF NOT has_function_privilege('orgpilot_agent_runtime',
                    'agent_jobs.save_candidate(text,int,uuid,int,text,text,jsonb)', 'EXECUTE')
                    OR NOT has_function_privilege('orgpilot_agent_runtime',
                        'agent_jobs.load_checkpoint(text,int,uuid)', 'EXECUTE')
                    OR has_function_privilege('orgpilot_api',
                        'agent_jobs.save_candidate(text,int,uuid,int,text,text,jsonb)', 'EXECUTE')
                    OR has_function_privilege('orgpilot_worker',
                        'agent_jobs.load_candidates(text,int,uuid)', 'EXECUTE') THEN
                    RAISE EXCEPTION 'Artifact operation privileges differ from ownership';
                END IF;
            END
            $check$;
            SET CONSTRAINTS ALL IMMEDIATE;
            """, db, transaction);
        await command.ExecuteNonQueryAsync();
        await transaction.RollbackAsync();
        Console.WriteLine("PASS Agent artifacts are immutable, job-scoped and recoverable across attempts");
        return 1;
    }
}
