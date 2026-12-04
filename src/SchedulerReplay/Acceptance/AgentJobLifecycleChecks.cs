using Npgsql;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.Acceptance;

internal static class AgentJobLifecycleChecks
{
    internal static async Task<int> RunAsync(string connection)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var transaction = await db.BeginTransactionAsync();

        await using (var policy = new NpgsqlCommand("SELECT * FROM agent_jobs.lifecycle_policy()", db, transaction))
        await using (var reader = await policy.ExecuteReaderAsync())
        {
            if (!await reader.ReadAsync()
                || reader.GetInt32(0) != DurableJobPolicy.DaySeconds
                || reader.GetInt32(1) != DurableJobPolicy.LeaseSeconds
                || reader.GetInt32(2) != DurableJobPolicy.HeartbeatSeconds
                || reader.GetInt32(3) != DurableJobPolicy.PollSeconds
                || reader.GetInt32(4) != DurableJobPolicy.RetrySeconds
                || reader.GetInt32(5) != DurableJobPolicy.MaximumAttempts
                || await reader.ReadAsync())
            {
                throw new InvalidDataException("Agent and Worker durable lifecycle policies differ.");
            }
        }

        await using var privileges = new NpgsqlCommand("""
            DO $check$
            BEGIN
                IF NOT has_function_privilege('orgpilot_api',
                    'agent_jobs.enqueue(text,text,text,text,text,jsonb,timestamptz,text,jsonb)', 'EXECUTE')
                    OR NOT has_function_privilege('orgpilot_api', 'agent_jobs.reconcile()', 'EXECUTE')
                    OR NOT has_function_privilege('orgpilot_agent_runtime', 'agent_jobs.claim(text[])', 'EXECUTE')
                    OR NOT has_function_privilege('orgpilot_agent_runtime', 'agent_jobs.renew(text,int,uuid)', 'EXECUTE')
                    OR NOT has_function_privilege('orgpilot_agent_runtime',
                        'agent_jobs.fail(text,int,uuid,text,boolean)', 'EXECUTE')
                    OR has_function_privilege('orgpilot_agent_runtime',
                        'agent_jobs.enqueue(text,text,text,text,text,jsonb,timestamptz,text,jsonb)', 'EXECUTE')
                    OR has_function_privilege('orgpilot_agent_runtime', 'agent_jobs.reconcile()', 'EXECUTE')
                    OR has_function_privilege('orgpilot_agent_runtime',
                        'agent_jobs.current_attempt(text,int,uuid)', 'EXECUTE')
                    OR has_function_privilege('orgpilot_api', 'agent_jobs.claim(text[])', 'EXECUTE')
                    OR has_function_privilege('orgpilot_worker', 'agent_jobs.claim(text[])', 'EXECUTE') THEN
                    RAISE EXCEPTION 'Agent lifecycle operation grants do not match ownership';
                END IF;
                IF EXISTS (
                    SELECT 1 FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
                    CROSS JOIN LATERAL aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) acl
                    WHERE n.nspname = 'agent_jobs' AND acl.grantee = 0 AND acl.privilege_type = 'EXECUTE'
                ) THEN
                    RAISE EXCEPTION 'Agent lifecycle function executable by PUBLIC';
                END IF;
            END
            $check$;
            """, db, transaction);
        await privileges.ExecuteNonQueryAsync();

        // Unique job types isolate claims from any other work. All fixture writes roll back.
        await using var behavior = new NpgsqlCommand("""
            DO $check$
            DECLARE
                prefix text := gen_random_uuid()::text;
                a text := prefix || '-a';
                b text := prefix || '-b';
                c text := prefix || '-c';
                d text := prefix || '-d';
                e text := prefix || '-e';
                deadline timestamptz := clock_timestamp() + interval '1 minute';
                metadata jsonb := '{"actor_id":"fixture","scope_fingerprint":"fixture"}';
                claimed record;
                old_token uuid;
                new_token uuid;
            BEGIN
                IF agent_jobs.enqueue(a, a, NULL, a, 'context-a', metadata, deadline, 'trace', '[]') <> a
                    OR agent_jobs.enqueue(gen_random_uuid()::text, a, NULL, a, 'context-a',
                        metadata, deadline, 'trace', '[]') <> a THEN
                    RAISE EXCEPTION 'Duplicate logical request did not return the same committed job';
                END IF;
                BEGIN
                    PERFORM agent_jobs.enqueue(gen_random_uuid()::text, a, NULL, a, 'different-context',
                        metadata, deadline, 'trace', '[]');
                    RAISE EXCEPTION 'Conflicting logical request accepted';
                EXCEPTION WHEN invalid_parameter_value THEN NULL;
                END;
                BEGIN
                    PERFORM agent_jobs.enqueue(d, d, NULL, d, 'context-d', metadata, deadline, 'trace',
                        jsonb_build_array(jsonb_build_object('job_id', d, 'kind', 'requires_success')));
                    RAISE EXCEPTION 'Unsealed/self prerequisite accepted';
                EXCEPTION WHEN invalid_parameter_value THEN NULL;
                END;
                PERFORM agent_jobs.enqueue(b, b, NULL, b, 'context-b', metadata, deadline, 'trace',
                    jsonb_build_array(jsonb_build_object('job_id', a, 'kind', 'requires_completion')));
                PERFORM agent_jobs.enqueue(c, c, NULL, c, 'context-c', metadata, deadline, 'trace',
                    jsonb_build_array(jsonb_build_object('job_id', a, 'kind', 'requires_success')));
                PERFORM agent_jobs.enqueue(e, e, NULL, e, 'context-e', metadata, deadline, 'trace',
                    jsonb_build_array(jsonb_build_object('job_id', c, 'kind', 'requires_success')));

                IF EXISTS (SELECT 1 FROM agent_jobs.claim(ARRAY[b, c, e])) THEN
                    RAISE EXCEPTION 'Dependent work claimed before prerequisite terminal result';
                END IF;
                SELECT * INTO STRICT claimed FROM agent_jobs.claim(ARRAY[a]);
                old_token := claimed.lease_token;
                IF claimed.job_id <> a OR claimed.attempt_number <> 1
                    OR agent_jobs.renew(a, 1, gen_random_uuid()) IS NOT NULL
                    OR agent_jobs.fail(a, 1, gen_random_uuid(), 'fixture-failure', false)
                    OR EXISTS (SELECT 1 FROM agent_jobs.claim(ARRAY[a])) THEN
                    RAISE EXCEPTION 'Claim or lease fencing violated';
                END IF;
                IF agent_jobs.renew(a, 1, old_token) IS NULL THEN
                    RAISE EXCEPTION 'Current leased attempt cannot renew';
                END IF;

                -- Force a lease expiry without sleeps; the migration owner alone can mutate fixture rows.
                UPDATE agent_jobs.jobs SET lease_until = clock_timestamp() - interval '3 seconds' WHERE job_id = a;
                IF agent_jobs.renew(a, 1, old_token) IS NOT NULL
                    OR agent_jobs.fail(a, 1, old_token, 'fixture-failure', true) THEN
                    RAISE EXCEPTION 'Expired attempt can still change its job';
                END IF;
                PERFORM agent_jobs.reconcile();
                SELECT * INTO STRICT claimed FROM agent_jobs.claim(ARRAY[a]);
                new_token := claimed.lease_token;
                IF claimed.attempt_number <> 2 OR new_token = old_token
                    OR agent_jobs.renew(a, 1, old_token) IS NOT NULL
                    OR agent_jobs.fail(a, 1, old_token, 'fixture-failure', false) THEN
                    RAISE EXCEPTION 'Recovered attempt not fenced from its predecessor';
                END IF;
                IF NOT agent_jobs.fail(a, 2, new_token, 'fixture-failure', true) THEN
                    RAISE EXCEPTION 'Current attempt could not record failure';
                END IF;
                PERFORM agent_jobs.reconcile();
                IF (SELECT state FROM agent_jobs.jobs WHERE job_id = a) <> 'failed'
                    OR (SELECT state FROM agent_jobs.jobs WHERE job_id = c) <> 'blocked'
                    OR (SELECT state FROM agent_jobs.jobs WHERE job_id = e) <> 'blocked'
                    OR EXISTS (SELECT 1 FROM agent_jobs.claim(ARRAY[a, c, e]))
                    OR agent_jobs.fail(a, 2, new_token, 'fixture-failure', true) THEN
                    RAISE EXCEPTION 'Retry exhaustion or recursive hard dependency blocking failed';
                END IF;
                SELECT * INTO STRICT claimed FROM agent_jobs.claim(ARRAY[b]);
                IF claimed.job_id <> b THEN
                    RAISE EXCEPTION 'Completion dependency did not survive failed analysis';
                END IF;

                PERFORM agent_jobs.enqueue(d, d, NULL, d, 'context-d', metadata, deadline, 'trace', '[]');
                UPDATE agent_jobs.jobs SET deadline_at = clock_timestamp() - interval '1 second' WHERE job_id = d;
                PERFORM agent_jobs.reconcile();
                IF (SELECT state FROM agent_jobs.jobs WHERE job_id = d) <> 'failed'
                    OR (SELECT failure_code FROM agent_jobs.jobs WHERE job_id = d) <> 'deadline'
                    OR EXISTS (SELECT 1 FROM agent_jobs.claim(ARRAY[d])) THEN
                    RAISE EXCEPTION 'Expired unclaimed job not reconciled';
                END IF;
            END
            $check$;
            SET CONSTRAINTS ALL IMMEDIATE;
            """, db, transaction);
        await behavior.ExecuteNonQueryAsync();
        await transaction.RollbackAsync();

        Console.WriteLine("PASS Agent and Worker share the evaluation lifecycle policy");
        Console.WriteLine("PASS Agent job operation privileges preserve Backend/runtime ownership");
        Console.WriteLine("PASS Agent job idempotency, sealed dependencies, lease fencing, recovery and terminal failure");
        return 3;
    }
}
