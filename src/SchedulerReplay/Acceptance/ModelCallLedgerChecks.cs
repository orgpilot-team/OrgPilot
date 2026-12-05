using Npgsql;

namespace OrgPilot.Acceptance;

internal static class ModelCallLedgerChecks
{
    internal static async Task<int> RunAsync(string connection)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var transaction = await db.BeginTransactionAsync();
        await using var command = new NpgsqlCommand("""
            DO $check$
            DECLARE
                r text := gen_random_uuid()::text;
                a text := gen_random_uuid()::text;
                b text := gen_random_uuid()::text;
                cutoff timestamptz := clock_timestamp() + interval '1 minute';
                hash text := repeat('a',64);
                t1 uuid;
                t2 uuid;
                receipt jsonb;
                id uuid;
            BEGIN
                INSERT INTO run_control.runs(id,replay_id,drop_day,plan,due_at,trace_parent)
                    VALUES(r,r,0,'{}',cutoff,'fixture');
                PERFORM agent_jobs.enqueue(a,a,r,a,'a','{"fixture":true}',cutoff,'trace','[]');
                PERFORM agent_jobs.enqueue(b,b,r,b,'b','{"fixture":true}',cutoff,'trace','[]');
                SELECT lease_token INTO STRICT t1 FROM agent_jobs.claim(ARRAY[a]);
                SELECT lease_token INTO STRICT t2 FROM agent_jobs.claim(ARRAY[b]);
                receipt := agent_jobs.reserve_model_call(a,1,t1,'generate',hash,'fixture','model',1000,1000,1500,1500);
                IF receipt->>'status' <> 'reserved' THEN RAISE EXCEPTION 'Reservation failed'; END IF;
                id := (receipt->>'call_id')::uuid;
                IF agent_jobs.reserve_model_call(b,1,t2,'generate',hash,'fixture','model',1000,1000,1500,1500)
                    ->>'status' <> 'budget-exhausted'
                    OR agent_jobs.reserve_model_call(a,1,t1,'generate',hash,'fixture','model',1000,1000,1500,1500)
                    ->>'status' <> 'in-flight' THEN
                    RAISE EXCEPTION 'Shared budget or duplicate-call fencing failed';
                END IF;
                IF agent_jobs.settle_model_call(b,1,t2,id,'succeeded',100,100,10,'{}',NULL,false)
                    OR NOT agent_jobs.settle_model_call(a,1,t1,id,'succeeded',100,100,10,'{}',NULL,false)
                    OR agent_jobs.settle_model_call(a,1,t1,id,'succeeded',100,100,10,'{}',NULL,false) THEN
                    RAISE EXCEPTION 'Receipt settlement ownership or immutability failed';
                END IF;
                IF agent_jobs.reserve_model_call(a,1,t1,'generate',hash,'fixture','model',1000,1000,1500,1500)
                    ->>'status' <> 'completed'
                    OR (SELECT charged_usd FROM agent_jobs.model_calls WHERE call_id = id) <> 0.3 THEN
                    RAISE EXCEPTION 'Committed completion recovery or exact cost failed';
                END IF;
                receipt := agent_jobs.reserve_model_call(b,1,t2,'generate',hash,'fixture','model',1000,1000,1500,1500);
                IF receipt->>'status' <> 'reserved' THEN RAISE EXCEPTION 'Released budget not available'; END IF;
                id := (receipt->>'call_id')::uuid;
                IF NOT agent_jobs.settle_model_call(b,1,t2,id,'unknown',NULL,NULL,10,NULL,'transport-unknown',true)
                    OR (SELECT charged_usd FROM agent_jobs.model_calls WHERE call_id = id) <> 3
                    OR agent_jobs.reserve_model_call(b,1,t2,'generate',hash,'fixture','model',1000,1000,1500,1500)
                        ->>'status' <> 'budget-exhausted' THEN
                    RAISE EXCEPTION 'Uncertain request released its budget';
                END IF;
                IF has_table_privilege('orgpilot_agent_runtime','agent_jobs.model_calls','SELECT,INSERT,UPDATE,DELETE')
                    OR has_function_privilege('orgpilot_api',
                        'agent_jobs.settle_model_call(text,int,uuid,uuid,text,int,int,int,text,text,boolean)','EXECUTE') THEN
                    RAISE EXCEPTION 'Direct model ledger access granted';
                END IF;
            END
            $check$;
            SET CONSTRAINTS ALL IMMEDIATE;
            """, db, transaction);
        await command.ExecuteNonQueryAsync();
        await transaction.RollbackAsync();
        Console.WriteLine("PASS Model call reservations, exact settlement, shared daily cap and durable recovery");
        return 1;
    }
}
