using System.Diagnostics;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using OrgPilot.BackgroundWorker.Modules.Reporting;
using OrgPilot.BackgroundWorker.Modules.RunOrchestration;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Persistence;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Observability;
using OrgPilot.Foundation.Persistence;

var smokeOnly = args is ["--smoke"];
var migrate = args is ["--migrate"];
var processDay = args.FirstOrDefault() == "--process-day";
var replaySnapshot = args.FirstOrDefault() == "--replay-snapshot";
var report = args.FirstOrDefault() == "--build-report-evidence";
var builder = Host.CreateApplicationBuilder(smokeOnly || migrate || processDay || replaySnapshot || report ? [] : args);
builder.Services.AddFoundationObservability(builder.Logging, builder.Configuration, "orgpilot-background-worker");
builder.Services.AddFoundationPersistence(builder.Configuration);
builder.Services.AddProtectedArchive(builder.Configuration);
builder.Services.AddDailyKpiProcessing(builder.Configuration.GetConnectionString("Product")!);
builder.Services.AddDailyAnalyticsProcessing(builder.Configuration.GetConnectionString("Product")!);
if (!smokeOnly && !migrate && !processDay && !replaySnapshot && !report)
{
    builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(builder.Configuration.GetConnectionString("Product")!));
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddSingleton<ReplayJobStore>();
    builder.Services.AddScoped<ReplayRestatementRunner>();
    builder.Services.AddScoped<ReplayStageExecutor>();
    builder.Services.AddHostedService<ReplayWorker>();
}

using var host = builder.Build();
if (migrate)
{
    await using var migrationScope = host.Services.CreateAsyncScope();
    await migrationScope.ServiceProvider.GetRequiredService<SnapshotKpiDbContext>().Database.MigrateAsync();
    var analytics = migrationScope.ServiceProvider.GetRequiredService<DailyAnalyticsDbContext>();
    if (analytics.Database.HasPendingModelChanges())
    {
        var snapshot = analytics.GetService<IMigrationsAssembly>().ModelSnapshot
            ?? throw new InvalidOperationException("Daily analytics migration snapshot is missing.");
        var before = analytics.GetService<IModelRuntimeInitializer>().Initialize(snapshot.Model, designTime: true);
        var after = analytics.GetService<IDesignTimeModel>().Model;
        var differences = analytics.GetService<IMigrationsModelDiffer>()
            .GetDifferences(before.GetRelationalModel(), after.GetRelationalModel());
        foreach (var command in analytics.GetService<IMigrationsSqlGenerator>().Generate(differences, after))
        {
            Console.Error.WriteLine("PENDING MODEL SQL (diagnostic only): " + command.CommandText);
        }
    }

    await analytics.Database.MigrateAsync();
    return;
}
if (report)
{
    var (snapshotId, predecessorId) = args switch
    {
        ["--build-report-evidence", var id, "--start-chain"] => (id, (string?)null),
        ["--build-report-evidence", var id, "--previous", var previous] => (id, previous),
        _ => throw new ArgumentException("Use --build-report-evidence SNAPSHOT_ID with --start-chain or --previous RESULT_ID.")
    };
    using var activity = new Activity("analytics.report-evidence").Start();
    await using var scope = host.Services.CreateAsyncScope();
    var result = await scope.ServiceProvider.GetRequiredService<DailyAnalyticsProcessor>().RunAsync(snapshotId, predecessorId);
    Console.WriteLine($"Daily analytics result: {result.Id}, workflow stages: {result.Workflows.Count}, internal candidates: {result.Reports.Count}");
    return;
}
if (processDay || replaySnapshot)
{
    using var activity = new Activity("analytics.daily-kpis").Start();
    await using var scope = host.Services.CreateAsyncScope();
    var processor = scope.ServiceProvider.GetRequiredService<DailyKpiProcessor>();
    ProjectionData projection;
    if (args is ["--replay-snapshot", var snapshotId])
    {
        projection = await processor.ReloadAsync(snapshotId);
    }
    else if (args is ["--process-day", var dayText, "--cutoff", var cutoffText] &&
             int.TryParse(dayText, CultureInfo.InvariantCulture, out var day) && day >= 2 &&
             DateOnly.TryParseExact(cutoffText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var cutoff))
    {
        var dataDirectory = builder.Configuration["DATA_DIR"]
            ?? throw new InvalidOperationException("DATA_DIR is required.");
        var active = await scope.ServiceProvider.GetRequiredService<ActiveConfigurationReader>().ReadAsync(day, default);
        projection = (await processor.PrepareAsync(dataDirectory, day, cutoff, active)).Projection;
    }
    else
    {
        throw new ArgumentException("Use --process-day N --cutoff yyyy-MM-dd or --replay-snapshot SNAPSHOT_ID.");
    }

    var results = await processor.CalculateAsync(projection);
    Console.WriteLine($"Snapshot: {projection.Snapshot.Id}; KPI runs: {results.Count}");
    return;
}
var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("WorkerStartup");
await host.StartAsync();

await using (var scope = host.Services.CreateAsyncScope())
{
    using var activity = FoundationObservability.Activities.StartActivity("worker.foundation.check");
    var db = scope.ServiceProvider.GetRequiredService<FoundationDbContext>();
    if (!await db.Database.CanConnectAsync())
    {
        throw new InvalidOperationException("Worker cannot connect to the product database.");
    }

    await ArchiveSmokeCheck.RunAsync(builder.Configuration["Archive:RootPath"]!);
    logger.LogInformation("Worker foundation ready: database and archive checks passed.");
}

if (smokeOnly)
{
    await host.StopAsync();
}
else
{
    await host.WaitForShutdownAsync();
}
