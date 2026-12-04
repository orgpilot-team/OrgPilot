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
            END
            $check$;
            """, db, transaction);
        await command.ExecuteNonQueryAsync();
        await transaction.RollbackAsync();
        Console.WriteLine("PASS Insight Brief persistence references the real occurrence and remains closed to direct access");
        return 1;
    }
}
