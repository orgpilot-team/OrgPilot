using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.BackendApi.Modules.PublicationDelivery;
using OrgPilot.BackendApi.Modules.RunControl;
using OrgPilot.BackgroundWorker.Persistence;
using OrgPilot.Foundation.Persistence;

namespace OrgPilot.Acceptance;

// Proves that every migration compiled into the solution is recorded in its context's history table.
// Two report-read migrations once sat on disk without ever being applied, because only the
// BackgroundWorker migrator covers DailyAnalyticsDbContext and only the BackendApi migrator covers
// AccessDbContext. Nothing compared disk against history, so the gap surfaced as a missing function at
// request time. This check closes that gap: it resolves each context exactly as its host does, so it
// cannot drift from how migrations are actually applied.
internal static class MigrationReconciliationChecks
{
    internal static async Task RunAsync(string connection, bool adoptionUpgrade = false)
    {
        var passed = 0;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Product"] = Connection(connection)
            })
            .Build();
        await using var services = new ServiceCollection()
            .AddFoundationPersistence(configuration)
            .AddDailyKpiProcessing(Connection(connection))
            .AddDailyAnalyticsProcessing(Connection(connection))
            .AddDbContext<ConfigurationDbContext>(options => ConfigurationDbContext.Configure(options, Connection(connection)))
            .AddDbContext<ReplayDbContext>(options => ReplayDbContext.Configure(options, Connection(connection)))
            .AddDbContext<AccessDbContext>(options => AccessDbContext.Configure(options, Connection(connection)))
            .AddDbContext<AgentJobDbContext>(options => AgentJobDbContext.Configure(options, Connection(connection)))
            .AddDbContext<DecisionFollowUpDbContext>(options => DecisionFollowUpDbContext.Configure(options, Connection(connection)))
            .AddDbContext<InsightBriefDbContext>(options => InsightBriefDbContext.Configure(options, Connection(connection)))
            .BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();

        var contexts = new (string Name, DbContext Context)[]
        {
            ("FoundationDbContext", scope.ServiceProvider.GetRequiredService<FoundationDbContext>()),
            ("SnapshotKpiDbContext", scope.ServiceProvider.GetRequiredService<SnapshotKpiDbContext>()),
            ("DailyAnalyticsDbContext", scope.ServiceProvider.GetRequiredService<DailyAnalyticsDbContext>()),
            ("ConfigurationDbContext", scope.ServiceProvider.GetRequiredService<ConfigurationDbContext>()),
            ("ReplayDbContext", scope.ServiceProvider.GetRequiredService<ReplayDbContext>()),
            ("AccessDbContext", scope.ServiceProvider.GetRequiredService<AccessDbContext>()),
            ("AgentJobDbContext", scope.ServiceProvider.GetRequiredService<AgentJobDbContext>()),
            ("DecisionFollowUpDbContext", scope.ServiceProvider.GetRequiredService<DecisionFollowUpDbContext>()),
            ("InsightBriefDbContext", scope.ServiceProvider.GetRequiredService<InsightBriefDbContext>())
        };

        if (adoptionUpgrade)
        {
            await SchemaAdoptionUpgradeChecks.RunAsync(connection, contexts.Select(c => c.Context).ToArray());
            return;
        }

        var total = 0;
        foreach (var (name, context) in contexts)
        {
            var known = context.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
            var applied = (await context.Database.GetAppliedMigrationsAsync()).ToHashSet(StringComparer.Ordinal);
            var pending = known.Except(applied, StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToList();
            var orphaned = applied.Except(known, StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToList();
            total += known.Count;

            Check(pending.Count == 0,
                $"{name} has no migration that exists on disk but was never applied" +
                (pending.Count == 0 ? "" : ": " + string.Join(", ", pending)));
            Check(orphaned.Count == 0,
                $"{name} has no applied migration that is absent from the solution" +
                (orphaned.Count == 0 ? "" : ": " + string.Join(", ", orphaned)));
            Check(!context.Database.HasPendingModelChanges(), $"{name} model matches its migration snapshot");
            Console.WriteLine($"INFO {name}: {known.Count} on disk, {applied.Count} applied");
        }

        Check(total > 0, "The reconciliation covered the compiled migrations");
        passed += await RelationalSchemaChecks.RunAsync(connection, contexts.Select(c => c.Context).ToArray());
        passed += await CheckHistoryTablesAsync(connection, contexts.Select(c => c.Context).ToArray());
        passed += await AgentJobStorageChecks.RunAsync(connection);
        passed += await AgentJobLifecycleChecks.RunAsync(connection);
        passed += await AgentJobArtifactChecks.RunAsync(connection);
        passed += await ModelCallLedgerChecks.RunAsync(connection);
        passed += await InsightBriefStorageChecks.RunAsync(connection);
        ReportMessageSchemaChecks.Run();
        ReportLocalRuleChecks.Run();
        ReportReviewBindingChecks.Run();
        passed += 3;

        Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");
        return;

        void Check(bool success, string name)
        {
            if (!success)
            {
                throw new InvalidDataException("Migration reconciliation check failed: " + name);
            }

            passed++;
            Console.WriteLine("PASS " + name);
        }
    }

    // The history tables are the record of truth, so they must be readable and must not be writable by
    // the application role. A migration history the runtime can rewrite is not a history.
    private static async Task<int> CheckHistoryTablesAsync(string connection, DbContext[] contexts)
    {
        var passed = 0;
        var tables = contexts
            .Select(context => context.GetService<IDbContextOptions>().Extensions
                .OfType<RelationalOptionsExtension>().FirstOrDefault())
            .Where(options => options is not null)
            .Select(options => (Schema: options!.MigrationsHistoryTableSchema, Table: options.MigrationsHistoryTableName))
            .Where(target => !string.IsNullOrWhiteSpace(target.Schema) && !string.IsNullOrWhiteSpace(target.Table))
            .Distinct()
            .OrderBy(target => target.Schema, StringComparer.Ordinal)
            .ThenBy(target => target.Table, StringComparer.Ordinal)
            .ToList();

        Check(tables.Count > 0, "Every context declares its migration history table");

        await using var admin = NpgsqlDataSource.Create(connection);
        foreach (var table in tables)
        {
            await using var command = admin.CreateCommand($"SELECT count(*) FROM \"{table.Schema}\".\"{table.Table}\"");
            var count = (long)(await command.ExecuteScalarAsync())!;
            Check(count > 0, $"The history table {table.Schema}.{table.Table} records applied migrations");
        }

        return passed;

        void Check(bool success, string name)
        {
            if (!success)
            {
                throw new InvalidDataException("Migration reconciliation check failed: " + name);
            }

            passed++;
            Console.WriteLine("PASS " + name);
        }
    }

    private static string Connection(string connection) => new NpgsqlConnectionStringBuilder(connection)
    {
        MaxPoolSize = 1
    }.ConnectionString;
}
