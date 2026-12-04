using Npgsql;

namespace OrgPilot.Acceptance;

internal static class InsightBriefStorageChecks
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
                j text := gen_random_uuid()::text;
                cutoff timestamptz := clock_timestamp() + interval '1 minute';
                token uuid;
                generation text;
                review text;
                receipt jsonb;
                call uuid;
            BEGIN
                IF NOT EXISTS (
                    SELECT 1 FROM pg_constraint c
                    WHERE c.conrelid = 'report_analysis.insight_briefs'::regclass
                        AND c.confrelid = 'signals.occurrences'::regclass
                        AND c.contype = 'f' AND cardinality(c.conkey) = 2 AND c.convalidated
                ) THEN
                    RAISE EXCEPTION 'Missing validated composite signal occurrence foreign key';
                END IF;
                BEGIN
                    INSERT INTO report_analysis.insight_briefs(id,result_id,episode_id)
                        VALUES ('fixture','missing','missing');
                    RAISE EXCEPTION 'Insight Brief without persisted occurrence accepted';
                EXCEPTION WHEN foreign_key_violation THEN NULL;
                END;
                IF EXISTS (
                    SELECT 1 FROM pg_roles r CROSS JOIN pg_class c
                    JOIN pg_namespace n ON n.oid = c.relnamespace
                    WHERE r.rolname IN ('orgpilot_api','orgpilot_worker','orgpilot_agent_runtime')
                        AND n.nspname = 'report_analysis' AND c.relkind = 'r'
                        AND has_table_privilege(r.oid,c.oid,'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
                ) THEN
                    RAISE EXCEPTION 'Report analysis tables expose direct application privileges';
                END IF;
                IF NOT has_function_privilege('orgpilot_api',
                    'report_analysis.read_review_binding(text,int,uuid,text,text,uuid)', 'EXECUTE')
                    OR has_function_privilege('orgpilot_agent_runtime',
                        'report_analysis.read_review_binding(text,int,uuid,text,text,uuid)', 'EXECUTE') THEN
                    RAISE EXCEPTION 'Review binding privileges do not preserve Backend ownership';
                END IF;
                INSERT INTO run_control.runs(id,replay_id,drop_day,plan,due_at,trace_parent)
                    VALUES(r,r,0,'{}',cutoff,'fixture');
                PERFORM agent_jobs.enqueue(j,'AnalyzeSignal',r,j,'fixture-' || j,
                    '{"contract_version":"1.0","prompt_version":"report-v1"}',cutoff,'trace','[]');
                SELECT lease_token INTO STRICT token FROM agent_jobs.claim(ARRAY['AnalyzeSignal']);
                INSERT INTO report_analysis.input_contexts(context_ref,job_id,revision,input_json,provenance,context_hash)
                    VALUES('fixture-' || j,j,1,'{}','{}',repeat('a',64));
                generation := agent_jobs.save_candidate(j,1,token,1,'generation',NULL,'{}');
                receipt := agent_jobs.reserve_model_call(j,1,token,'semantic-review-v1/candidate/1',
                    repeat('b',64),'fixture','model',1000,1000,10,10);
                call := (receipt->>'call_id')::uuid;
                IF NOT agent_jobs.settle_model_call(j,1,token,call,'succeeded',10,10,10,'{}',NULL,false) THEN
                    RAISE EXCEPTION 'Fixture call could not settle';
                END IF;
                review := agent_jobs.save_candidate(j,1,token,2,'review',generation,'{}');
                IF (SELECT count(*) FROM report_analysis.read_review_binding(j,1,token,generation,review,call)) <> 1
                    OR EXISTS (SELECT 1 FROM report_analysis.read_review_binding(j,1,gen_random_uuid(),generation,review,call))
                    OR EXISTS (SELECT 1 FROM report_analysis.read_review_binding(j,1,token,generation,review,gen_random_uuid()))
                    OR EXISTS (SELECT 1 FROM report_analysis.read_review_binding(j,1,token,review,generation,call)) THEN
                    RAISE EXCEPTION 'Exact current-fence review binding violated';
                END IF;
            END
            $check$;
            """, db, transaction);
        await command.ExecuteNonQueryAsync();
        await transaction.RollbackAsync();
        Console.WriteLine("PASS Insight Brief persistence references the real occurrence and remains closed to direct access");
        return 1;
    }
}
