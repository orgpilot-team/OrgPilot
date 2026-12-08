using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Npgsql;

namespace OrgPilot.Acceptance;

// Inspect the actual migrated PostgreSQL catalog, not just EF's migration history.
// Excluded cross-context key references never count as a second table owner.
internal static class RelationalSchemaChecks
{
    private static readonly string[] Schemas =
    [
        "agent_jobs", "run_control", "decision_follow_up", "configuration", "identity_access",
        "scoped_evidence", "report_analysis", "submission", "intake", "snapshots", "kpi",
        "workflow", "signals", "report_evidence"
    ];

    // Npgsql/EF cannot describe the expression index directly. Its SQL migration is authoritative.
    private const string ExpressionIndex = "configuration.candidates.IX_candidates_CommandId_replay_prefix";

    internal static async Task<int> RunAsync(string connection, IReadOnlyList<DbContext> contexts)
    {
        var modeled = contexts.SelectMany(context => context.GetService<IDesignTimeModel>().Model
                .GetRelationalModel().Tables)
            .Where(table => !table.IsExcludedFromMigrations && Schemas.Contains(table.Schema))
            .ToArray();

        var issues = new List<string>();
        var names = modeled.Select(table => $"{table.Schema}.{table.Name}").ToArray();
        foreach (var duplicate in names.GroupBy(name => name).Where(group => group.Count() > 1))
        {
            issues.Add($"Duplicate migration ownership: {duplicate.Key}");
        }

        await using var source = NpgsqlDataSource.Create(connection);
        await using var db = await source.OpenConnectionAsync();
        var physical = new Dictionary<string, Dictionary<string, (string Type, bool Nullable)>>(StringComparer.Ordinal);
        await using (var command = new NpgsqlCommand("""
            SELECT n.nspname,c.relname,a.attname,pg_catalog.format_type(a.atttypid,a.atttypmod),NOT a.attnotnull
            FROM pg_catalog.pg_class c
            JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
            JOIN pg_catalog.pg_attribute a ON a.attrelid=c.oid
            WHERE n.nspname=ANY(@schemas) AND c.relkind IN ('r','p')
                AND a.attnum>0 AND NOT a.attisdropped
            ORDER BY n.nspname,c.relname,a.attnum
            """, db))
        {
            command.Parameters.AddWithValue("schemas", Schemas);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var name = $"{reader.GetString(0)}.{reader.GetString(1)}";
                if (!physical.TryGetValue(name, out var columns))
                {
                    physical[name] = columns = new(StringComparer.Ordinal);
                }
                columns.Add(reader.GetString(2), (reader.GetString(3),reader.GetBoolean(4)));
            }
        }

        foreach (var name in physical.Keys.Except(names, StringComparer.Ordinal))
        {
            issues.Add($"Table has no EF migration owner: {name}");
        }

        var actualConstraints = await ReadNamesAsync(db, """
            SELECT n.nspname,c.relname,k.conname
            FROM pg_catalog.pg_constraint k
            JOIN pg_catalog.pg_class c ON c.oid=k.conrelid
            JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
            WHERE n.nspname=ANY(@schemas) AND k.contype IN ('p','u','c','f')
            """);
        var actualIndexes = await ReadNamesAsync(db, """
            SELECT n.nspname,c.relname,i.relname
            FROM pg_catalog.pg_index x
            JOIN pg_catalog.pg_class c ON c.oid=x.indrelid
            JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
            JOIN pg_catalog.pg_class i ON i.oid=x.indexrelid
            WHERE n.nspname=ANY(@schemas)
                AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_constraint k WHERE k.conindid=i.oid
                    AND k.contype IN ('p','u','x'))
            """);

        foreach (var table in modeled)
        {
            var name = $"{table.Schema}.{table.Name}";
            if (!physical.TryGetValue(name,out var columns))
            {
                issues.Add($"Modeled table missing: {name}");
                continue;
            }
            Compare(name,"column",table.Columns.Select(column => column.Name),columns.Keys);
            foreach (var column in table.Columns)
            {
                if (columns.TryGetValue(column.Name,out var actual) &&
                    (Normalize(column.StoreType) != Normalize(actual.Type) || column.IsNullable != actual.Nullable))
                {
                    issues.Add($"{name}.{column.Name}: model {column.StoreType}/{column.IsNullable}, PostgreSQL {actual.Type}/{actual.Nullable}");
                }
            }

            var expectedConstraints = table.UniqueConstraints.Select(c => c.Name)
                .Concat(table.ForeignKeyConstraints.Select(c => c.Name))
                .Concat(table.CheckConstraints.Select(c => c.Name));
            Compare(name,"constraint",expectedConstraints,actualConstraints.GetValueOrDefault(name) ?? []);
            var expectedIndexes = table.Indexes.Select(index => index.Name);
            var indexes = actualIndexes.GetValueOrDefault(name) ?? [];
            Compare(name,"index",expectedIndexes,indexes.Where(index => $"{name}.{index}" != ExpressionIndex));
        }

        foreach (var issue in issues)
        {
            Console.WriteLine("SCHEMA MISMATCH " + issue);
        }

        if (issues.Count > 0)
        {
            throw new InvalidDataException($"EF/PostgreSQL schema reconciliation found {issues.Count} mismatches.");
        }

        Console.WriteLine($"PASS EF model covers {physical.Count} physical application tables with matching columns, constraints and indexes");
        return 1;

        void Compare(string table,string kind,IEnumerable<string?> expected,IEnumerable<string> actual)
        {
            var e = expected.Select(item => item ?? throw new InvalidDataException($"Unnamed {kind} on {table}.")).ToHashSet(StringComparer.Ordinal);
            var a = actual.ToHashSet(StringComparer.Ordinal);
            foreach (var item in e.Except(a))
            {
                issues.Add($"{table}: modeled {kind} absent in PostgreSQL: {item}");
            }
            foreach (var item in a.Except(e))
            {
                issues.Add($"{table}: PostgreSQL {kind} absent in model: {item}");
            }
        }
    }

    private static async Task<Dictionary<string,List<string>>> ReadNamesAsync(NpgsqlConnection db,string sql)
    {
        var result = new Dictionary<string,List<string>>(StringComparer.Ordinal);
        await using var command = new NpgsqlCommand(sql,db);
        command.Parameters.AddWithValue("schemas",Schemas);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var table = $"{reader.GetString(0)}.{reader.GetString(1)}";
            if (!result.TryGetValue(table,out var names))
            {
                result[table] = names = [];
            }
            names.Add(reader.GetString(2));
        }
        return result;
    }

    private static string Normalize(string type) => type switch
    {
        "int" or "int4" => "integer",
        "int8" => "bigint",
        "bool" => "boolean",
        "timestamptz" => "timestamp with time zone",
        "timestamp" => "timestamp without time zone",
        _ => type.Replace("varchar(", "character varying(",StringComparison.Ordinal)
    };
}
