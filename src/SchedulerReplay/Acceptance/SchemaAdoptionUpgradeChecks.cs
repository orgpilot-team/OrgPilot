using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace OrgPilot.Acceptance;

// Verify the historical-to-modeled schema transition on an independent database.
// Targets are intentionally frozen to this refactor, so subsequent product migrations
// cannot cause this test to roll back or rewrite unrelated schema changes.
internal static class SchemaAdoptionUpgradeChecks
{
    private const string Database = "orgpilot_schema_upgrade";

    private static readonly (string Context, string Before, string After)[] Targets =
    [
        ("FoundationDbContext", "20261129062852_RenameAnalyticsMigrationHistories",
            "20261129062852_RenameAnalyticsMigrationHistories"),
        ("ConfigurationDbContext", "20261203140000_FirstInstallAudit",
            "20261208092000_ConfigurationBootstrapSchemaModel"),
        ("ReplayDbContext", "20261207176000_ReplayDecisions",
            "20261208100000_ReplayDependencyConstraintModel"),
        ("AccessDbContext", "20261201113100_CommandReceiptAppendPolicy",
            "20261208091000_AccessSchemaModel"),
        ("AgentJobDbContext", "20261207171000_DocumentJobs",
            "20261208090000_AgentJobSchemaModel"),
        ("DecisionFollowUpDbContext", "20261207150000_SignalDispositions",
            "20261208093000_DecisionHistoryIndexModel"),
        ("SnapshotKpiDbContext", "20261205154500_EligibleKpiEntity",
            "20261208100000_ReportQueryCheckSchemaModel"),
        ("DailyAnalyticsDbContext", "20261205160000_RecordedDecisionEffects",
            "20261208092000_DecisionEffectSchemaModel"),
        ("InsightBriefDbContext", "20261207175000_RestatementPublication",
            "20261208091000_ReportSchemaModel")
    ];

    internal static async Task RunAsync(string connection, IReadOnlyList<DbContext> contexts)
    {
        var settings = new NpgsqlConnectionStringBuilder(connection);
        if (settings.Database != Database || settings.Username != "orgpilot_migrator")
        {
            throw new InvalidOperationException("Schema adoption requires the isolated migration test database.");
        }

        await using var source = NpgsqlDataSource.Create(connection);
        await using var db = await source.OpenConnectionAsync();
        await using (var empty = new NpgsqlCommand("""
            SELECT count(*) FROM pg_catalog.pg_class c
            JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind IN ('r', 'p')
                AND n.nspname NOT IN ('pg_catalog', 'information_schema')
                AND n.nspname NOT LIKE 'pg_toast%'
                AND n.nspname NOT LIKE 'pg_temp%'
            """, db))
        {
            if ((long)(await empty.ExecuteScalarAsync())! != 0)
            {
                throw new InvalidOperationException("Schema adoption test database must be empty.");
            }
        }

        var byName = contexts.ToDictionary(context => context.GetType().Name, StringComparer.Ordinal);
        var adoptionCount = 0;
        foreach (var target in Targets)
        {
            var context = byName[target.Context];
            var known = context.Database.GetMigrations().ToArray();
            var first = Array.IndexOf(known, target.Before);
            var last = Array.IndexOf(known, target.After);
            if (first < 0 || last < first)
            {
                throw new InvalidOperationException($"Historical adoption targets missing: {target.Context}");
            }

            var assembly = context.GetService<IMigrationsAssembly>();
            foreach (var id in known.Skip(first + 1).Take(last - first))
            {
                var migration = assembly.CreateMigration(assembly.Migrations[id], context.Database.ProviderName!);
                if (migration.UpOperations.Count != 0 || migration.DownOperations.Count != 0)
                {
                    throw new InvalidOperationException($"Schema adoption must not execute physical DDL: {id}");
                }

                adoptionCount++;
            }

            await context.GetService<IMigrator>().MigrateAsync(target.Before);
            await VerifyHistoryAsync(context, target.Before);
        }

        if (adoptionCount != 11)
        {
            throw new InvalidOperationException($"Expected 11 metadata-only migrations, found {adoptionCount}.");
        }

        await SeedAsync(db);
        var beforeRows = await ReadFixtureAsync(db);
        var beforeSchema = await ReadSchemaAsync(db);

        foreach (var target in Targets)
        {
            var context = byName[target.Context];
            await context.GetService<IMigrator>().MigrateAsync(target.After);
            await VerifyHistoryAsync(context, target.After);
        }

        if (beforeRows != await ReadFixtureAsync(db))
        {
            throw new InvalidDataException("Schema adoption modified existing run, job, attempt or model-call data.");
        }

        if (beforeSchema != await ReadSchemaAsync(db))
        {
            throw new InvalidDataException("Schema adoption modified the PostgreSQL catalog.");
        }

        Console.WriteLine("PASS historical database upgraded through all 11 metadata-only migrations");
        Console.WriteLine("PASS persisted run, job, attempt and model-call fixture is unchanged");
        Console.WriteLine("PASS PostgreSQL columns, constraints, indexes, functions, triggers, RLS and grants are unchanged");
        // The historical adoption gate above deliberately stops at its frozen
        // targets. Continue from that populated pre-presentation schema in the
        // same isolated database, using the normal host migration order.
        await SeedPresentationUpgradeAsync(db);
        using var beforePresentation = await ReadPresentationFixtureAsync(db);
        foreach (var target in Targets)
        {
            var context = byName[target.Context];
            await context.Database.MigrateAsync();
            await VerifyHistoryAsync(context, context.Database.GetMigrations().Last());
            if (context.Database.HasPendingModelChanges())
            {
                throw new InvalidDataException($"Pending model changes after upgrade: {target.Context}");
            }
        }

        using var afterPresentation = await ReadPresentationFixtureAsync(db);
        if (!JsonElement.DeepEquals(beforePresentation.RootElement, afterPresentation.RootElement))
        {
            throw new InvalidDataException("Presentation upgrade changed persisted historical data.");
        }

        await using var provenance = new NpgsqlCommand("""
            SELECT proposal_sources IS NULL
            FROM report_analysis.published_versions
            WHERE version_ref = 'report-version/schema-upgrade-report'
            """, db);
        if (await provenance.ExecuteScalarAsync() is not true)
        {
            throw new InvalidDataException("Presentation upgrade added proposal sources to a historical report.");
        }

        await using var check = new NpgsqlCommand("""
            SELECT
                (SELECT chart_bundle_json IS NULL AND chart_bundle_hash IS NULL
                    FROM agent_jobs.question_answers WHERE job_id='schema-upgrade-job')
                AND (SELECT chart_bundle_json IS NULL AND chart_bundle_hash IS NULL
                    FROM report_analysis.published_versions WHERE version_ref='report-version/schema-upgrade-report')
                AND to_regclass('kpi.period_revenue') IS NOT NULL
                AND to_regclass('kpi.period_population') IS NOT NULL
                AND to_regclass('kpi.long_period_population') IS NOT NULL
                AND to_regclass('kpi.dashboard_support') IS NOT NULL
                AND NOT has_table_privilege('orgpilot_api','kpi.dashboard_support','SELECT')
                AND NOT has_table_privilege('orgpilot_api','kpi.dashboard_support','INSERT')
                AND NOT has_table_privilege('orgpilot_agent_runtime','kpi.dashboard_support','SELECT')
                AND NOT has_table_privilege('orgpilot_api','kpi.period_revenue','INSERT')
                AND NOT has_table_privilege('orgpilot_agent_runtime','agent_jobs.question_answers','SELECT')
            """, db);
        if (await check.ExecuteScalarAsync() is not true)
        {
            throw new InvalidDataException("Presentation upgrade created chart data or expanded restricted permissions.");
        }

        Console.WriteLine("PASS populated pre-presentation database upgraded to all current migrations");
        Console.WriteLine("PASS historical execution, answer and report data are preserved");
        Console.WriteLine("PASS historical published report retains null proposal sources");
        Console.WriteLine("PASS historical chart fields remain null; new period tables and restricted grants are present");
        var schemaChecks = await RelationalSchemaChecks.RunAsync(connection, contexts);
        Console.WriteLine($"Passed: {7 + schemaChecks}, Failed: 0, Skipped: 0");
    }

    private static async Task SeedPresentationUpgradeAsync(NpgsqlConnection db)
    {
        // Storage fixtures use existing foreign keys and historical payloads;
        // no model/provider call or attempt-owned production write is simulated.
        await using var command = new NpgsqlCommand("""
            INSERT INTO agent_jobs.candidates(candidate_ref,job_id,attempt_number,candidate_kind,revision,
                input_context_ref,payload,payload_hash,trace_id)
            VALUES ('schema-upgrade-candidate','schema-upgrade-job',1,'generation',1,'schema-upgrade-input',
                '{}',encode(sha256(convert_to('{}','UTF8')),'hex'),'schema-upgrade');
            INSERT INTO agent_jobs.question_answers(job_id,attempt_number,candidate_ref,receipt_ref,
                payload,trace_id,accepted_at)
            VALUES ('schema-upgrade-job',1,'schema-upgrade-candidate','schema-upgrade-answer-receipt',
                '{"answer_status":"data_unavailable","rows":[]}','schema-upgrade',clock_timestamp());
            INSERT INTO report_analysis.published_versions(version_ref,replay_id,run_id,report_id,report_day,
                manager_id,scope_id,snapshot_id,organization_version,policy_version,configuration_version,
                version_kind,validation_receipt_ref,payload_json,content_hash,trace_id)
            VALUES ('report-version/schema-upgrade-report','schema-upgrade-replay','schema-upgrade-run',
                'schema-upgrade-report',1,'schema-upgrade-manager','ORG','schema-upgrade-snapshot',
                'schema-upgrade-org','schema-upgrade-policy','schema-upgrade-config','as_reported',
                'schema-upgrade-report-receipt','{"manager_id":"schema-upgrade-manager","report_day":1,"items":[]}',
                encode(sha256(convert_to('{"manager_id":"schema-upgrade-manager","report_day":1,"items":[]}',
                    'UTF8')),'hex'),repeat('a',32));
            """, db);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<JsonDocument> ReadPresentationFixtureAsync(NpgsqlConnection db)
    {
        // Compare the historical data required after the upgrade. The current schema can add other fields.
        await using var command = new NpgsqlCommand("""
            SELECT jsonb_build_array(
                jsonb_build_array(r.id, r.replay_id, r.drop_day, r.plan, r.state),
                jsonb_build_array(j.job_id, j.job_type, j.logical_key, j.input_context_ref,
                    j.trusted_context, j.deadline_at, j.attempt_number),
                jsonb_build_array(a.attempt_number, a.lease_token, a.ended_at, a.outcome),
                jsonb_build_array(m.step_key, m.ordinal, m.request_hash, m.provider, m.model,
                    m.state, m.charged_usd, m.input_tokens, m.output_tokens, m.completion),
                jsonb_build_array(c.candidate_ref, c.candidate_kind, c.revision, c.input_context_ref,
                    c.payload, c.payload_hash),
                jsonb_build_array(q.receipt_ref, q.payload, q.accepted_at),
                jsonb_build_array(p.version_ref, p.report_id, p.report_day, p.manager_id, p.scope_id,
                    p.snapshot_id, p.organization_version, p.policy_version, p.configuration_version,
                    p.version_kind, p.validation_receipt_ref, p.payload_json, p.content_hash, p.trace_id))::text
            FROM run_control.runs r
            JOIN agent_jobs.jobs j ON j.run_id = r.id
            JOIN agent_jobs.attempts a ON a.job_id = j.job_id AND a.attempt_number = j.attempt_number
            JOIN agent_jobs.model_calls m ON m.run_id = r.id AND m.job_id = j.job_id AND m.attempt_number = a.attempt_number
            JOIN agent_jobs.question_answers q ON q.job_id = j.job_id AND q.attempt_number = a.attempt_number
            JOIN agent_jobs.candidates c ON c.candidate_ref = q.candidate_ref
                AND c.job_id = q.job_id AND c.attempt_number = q.attempt_number
            JOIN report_analysis.published_versions p ON p.run_id = r.id AND p.replay_id = r.replay_id
            WHERE r.id = 'schema-upgrade-run' AND j.job_id = 'schema-upgrade-job'
                AND p.version_ref = 'report-version/schema-upgrade-report'
            """, db);
        return JsonDocument.Parse((string?)await command.ExecuteScalarAsync()
            ?? throw new InvalidDataException("Historical presentation upgrade fixture is missing."));
    }

    private static async Task VerifyHistoryAsync(DbContext context, string target)
    {
        var expected = context.Database.GetMigrations()
            .TakeWhile(id => StringComparer.Ordinal.Compare(id, target) <= 0);
        var applied = await context.Database.GetAppliedMigrationsAsync();
        if (!applied.SequenceEqual(expected))
        {
            throw new InvalidDataException($"Incorrect migration history at {context.GetType().Name}: {target}");
        }
    }

    private static async Task SeedAsync(NpgsqlConnection db)
    {
        // Synthetic receipts deliberately have no provider request or actual model cost.
        await using var command = new NpgsqlCommand("""
            INSERT INTO run_control.runs(id,replay_id,drop_day,plan,due_at,state,trace_parent)
            VALUES ('schema-upgrade-run','schema-upgrade-replay',1,'{}',clock_timestamp(),'succeeded','schema-upgrade');
            INSERT INTO agent_jobs.jobs(job_id,job_type,run_id,logical_key,input_context_ref,
                trusted_context,deadline_at,attempt_number,trace_id)
            VALUES ('schema-upgrade-job','fixture','schema-upgrade-run','schema-upgrade-key',
                'schema-upgrade-input','{}',clock_timestamp() + interval '1 hour',1,'schema-upgrade');
            INSERT INTO agent_jobs.attempts(job_id,attempt_number,lease_token,ended_at,outcome,trace_id)
            VALUES ('schema-upgrade-job',1,gen_random_uuid(),clock_timestamp(),'fixture','schema-upgrade');
            INSERT INTO agent_jobs.model_calls(run_id,job_id,attempt_number,step_key,ordinal,request_hash,
                provider,model,input_bound,output_bound,input_rate,output_rate,reserved_usd,charged_usd,
                input_tokens,output_tokens,state,completion,latency_ms,trace_id,finished_at)
            VALUES ('schema-upgrade-run','schema-upgrade-job',1,'fixture',1,repeat('a',64),
                'fixture-provider','fixture-model',10,10,0,0,0,0,1,1,'succeeded',
                'synthetic upgrade fixture',1,'schema-upgrade',clock_timestamp());
            """, db);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string> ReadFixtureAsync(NpgsqlConnection db)
    {
        await using var command = new NpgsqlCommand("""
            SELECT jsonb_build_array(to_jsonb(r),to_jsonb(j),to_jsonb(a),to_jsonb(c))::text
            FROM run_control.runs r
            JOIN agent_jobs.jobs j ON j.run_id = r.id
            JOIN agent_jobs.attempts a ON a.job_id = j.job_id
            JOIN agent_jobs.model_calls c ON c.job_id = a.job_id AND c.attempt_number = a.attempt_number
            WHERE r.id = 'schema-upgrade-run'
            """, db);
        return (string?)await command.ExecuteScalarAsync()
            ?? throw new InvalidDataException("Upgrade fixture is missing.");
    }

    private static async Task<string> ReadSchemaAsync(NpgsqlConnection db)
    {
        // Catalog definitions are compared in the same database, not normalized against
        // another server or reconstructed from the EF model. Migration history rows are
        // deliberately not included; their contents are checked independently.
        await using var command = new NpgsqlCommand("""
            WITH schemas AS (
                SELECT oid,nspname,nspacl,nspowner FROM pg_catalog.pg_namespace
                WHERE nspname NOT LIKE 'pg_%' AND nspname <> 'information_schema'
            ),
            relations AS (
                SELECT c.*,s.nspname FROM pg_catalog.pg_class c
                JOIN schemas s ON s.oid=c.relnamespace
            ),
            definitions AS (
                SELECT jsonb_build_array('schema',nspname,nspacl::text,nspowner)::text AS value FROM schemas
                UNION ALL
                SELECT jsonb_build_array('relation',nspname,relname,relkind,relowner,relacl::text,
                    relrowsecurity,relforcerowsecurity,reloptions::text)::text FROM relations
                UNION ALL
                SELECT jsonb_build_array('column',r.nspname,r.relname,a.attname,a.attnum,
                    pg_catalog.format_type(a.atttypid,a.atttypmod),a.attnotnull,a.attidentity,a.attgenerated,
                    a.attacl::text,pg_catalog.pg_get_expr(d.adbin,d.adrelid))::text
                FROM relations r JOIN pg_catalog.pg_attribute a ON a.attrelid=r.oid
                LEFT JOIN pg_catalog.pg_attrdef d ON d.adrelid=r.oid AND d.adnum=a.attnum
                WHERE a.attnum>0 AND NOT a.attisdropped
                UNION ALL
                SELECT jsonb_build_array('constraint',r.nspname,r.relname,k.conname,k.convalidated,
                    pg_catalog.pg_get_constraintdef(k.oid))::text
                FROM relations r JOIN pg_catalog.pg_constraint k ON k.conrelid=r.oid
                UNION ALL
                SELECT jsonb_build_array('index',r.nspname,r.relname,
                    pg_catalog.pg_get_indexdef(i.indexrelid),i.indisvalid)::text
                FROM relations r JOIN pg_catalog.pg_index i ON i.indrelid=r.oid
                UNION ALL
                SELECT jsonb_build_array('function',s.nspname,p.proname,p.proowner,p.proacl::text,
                    pg_catalog.pg_get_functiondef(p.oid))::text
                FROM schemas s JOIN pg_catalog.pg_proc p ON p.pronamespace=s.oid
                WHERE p.prokind IN ('f','p','w')
                UNION ALL
                SELECT jsonb_build_array('trigger',r.nspname,r.relname,t.tgenabled,
                    pg_catalog.pg_get_triggerdef(t.oid))::text
                FROM relations r JOIN pg_catalog.pg_trigger t ON t.tgrelid=r.oid
                WHERE NOT t.tgisinternal
                UNION ALL
                SELECT jsonb_build_array('policy',schemaname,tablename,policyname,permissive,roles,cmd,
                    qual,with_check)::text
                FROM pg_catalog.pg_policies WHERE schemaname IN (SELECT nspname FROM schemas)
                UNION ALL
                SELECT jsonb_build_array('view',nspname,relname,pg_catalog.pg_get_viewdef(oid))::text
                FROM relations WHERE relkind IN ('v','m')
            )
            SELECT string_agg(value, E'\n' ORDER BY value) FROM definitions
            """, db);
        return (string?)await command.ExecuteScalarAsync()
            ?? throw new InvalidDataException("Schema catalog is empty.");
    }
}
