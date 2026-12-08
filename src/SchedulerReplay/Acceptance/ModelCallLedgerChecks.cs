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
            -- Product jobs have no run_id and share one real UTC-day account
            -- across workloads. All reservations are simulated and rolled back.
            DO $product$
            DECLARE
                q text := gen_random_uuid()::text;
                d text := gen_random_uuid()::text;
                cutoff timestamptz := clock_timestamp() + interval '1 minute';
                hash text := repeat('b',64);
                qt uuid;
                dt uuid;
                receipt jsonb;
                call_id_value uuid;
            BEGIN
                PERFORM agent_jobs.enqueue(q,'AnswerManagerQuestion',NULL,q,'q','{"fixture":true}',cutoff,'trace','[]');
                PERFORM agent_jobs.enqueue(d,'AnalyzeDocument',NULL,d,'d','{"fixture":true}',cutoff,'trace','[]');
                SELECT lease_token INTO STRICT qt FROM agent_jobs.claim(ARRAY['AnswerManagerQuestion']);
                SELECT lease_token INTO STRICT dt FROM agent_jobs.claim(ARRAY['AnalyzeDocument']);
                receipt := agent_jobs.reserve_model_call(q,1,qt,'question',hash,'fixture','model',1000,1000,1500,1500);
                IF receipt->>'status' <> 'reserved' THEN RAISE EXCEPTION 'Product question reservation failed'; END IF;
                call_id_value := (receipt->>'call_id')::uuid;
                IF agent_jobs.reserve_model_call(d,1,dt,'document',hash,'fixture','model',1000,1000,1500,1500)
                    ->>'status' <> 'budget-exhausted' THEN
                    RAISE EXCEPTION 'Product workloads did not share their daily budget';
                END IF;
                IF NOT agent_jobs.settle_model_call(q,1,qt,call_id_value,'succeeded',100,100,10,'{}',NULL,false) THEN
                    RAISE EXCEPTION 'Product question settlement was refused';
                END IF;
                -- Read the updated row in a separate SQL statement. A subquery in
                -- the same expression as a volatile write can see the old snapshot.
                IF (SELECT charged_usd FROM agent_jobs.model_calls WHERE call_id=call_id_value)
                    IS DISTINCT FROM 0.3::numeric THEN
                    RAISE EXCEPTION 'Product question usage did not settle to the actual receipt amount';
                END IF;
                receipt := agent_jobs.reserve_model_call(d,1,dt,'document',hash,'fixture','model',1000,1000,1500,1500);
                IF receipt->>'status' <> 'reserved' THEN RAISE EXCEPTION 'Product shared budget was not released'; END IF;
                call_id_value := (receipt->>'call_id')::uuid;
                IF NOT agent_jobs.settle_model_call(d,1,dt,call_id_value,'succeeded',100,100,10,'{}',NULL,false) THEN
                    RAISE EXCEPTION 'Product document settlement was refused';
                END IF;
                IF (SELECT sum(charged_usd) FROM agent_jobs.model_calls WHERE job_id IN (q,d) AND run_id IS NULL)
                    IS DISTINCT FROM 0.6::numeric THEN
                    RAISE EXCEPTION 'Product document receipt or shared charge is incorrect';
                END IF;
            END
            $product$;
            SET CONSTRAINTS ALL IMMEDIATE;
            """, db, transaction);
        await command.ExecuteNonQueryAsync();
        await transaction.RollbackAsync();
        Console.WriteLine("PASS Model call reservations, exact settlement, shared daily cap and durable recovery");
        Console.WriteLine("PASS Product question and document share the configured UTC-day model budget");
        return 2;
    }
}
