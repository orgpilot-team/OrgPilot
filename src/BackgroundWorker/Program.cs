using System.Diagnostics;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OrgPilot.BackgroundWorker.Modules.Reporting;
using OrgPilot.BackgroundWorker.Modules.RunOrchestration;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Persistence;
using OrgPilot.ChartPresentation.Validation;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Observability;
using OrgPilot.Foundation.Persistence;

var smokeOnly = args is ["--smoke"];
var migrate = args is ["--migrate"];
var productDay = args.FirstOrDefault() == "--process-product-day";
var processDay = args.FirstOrDefault() == "--process-day" || productDay;
var replaySnapshot = args.FirstOrDefault() == "--replay-snapshot";
var report = args.FirstOrDefault() == "--build-report-evidence";
var rebuildWorkflow = args.FirstOrDefault() == "--rebuild-workflow-control";
var builder = Host.CreateApplicationBuilder(smokeOnly || migrate || processDay || replaySnapshot || report || rebuildWorkflow ? [] : args);
builder.Services.AddFoundationObservability(builder.Logging, builder.Configuration, "orgpilot-background-worker");
builder.Services.AddFoundationPersistence(builder.Configuration);
var chartPolicy = builder.Configuration.GetSection("ChartPresentation").Get<ChartPolicy>() ?? new ChartPolicy();
chartPolicy.Validate();
builder.Services.AddSingleton(chartPolicy);
builder.Services.AddProtectedArchive(builder.Configuration);
builder.Services.AddDailyKpiProcessing(builder.Configuration.GetConnectionString("Product")!);
builder.Services.AddDailyAnalyticsProcessing(builder.Configuration.GetConnectionString("Product")!);
if (!smokeOnly && !migrate && !processDay && !replaySnapshot && !report && !rebuildWorkflow)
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
    await migrationScope.ServiceProvider.GetRequiredService<DailyAnalyticsDbContext>().Database.MigrateAsync();
    return;
}
if (rebuildWorkflow)
{
    if (args is not ["--rebuild-workflow-control", var workflowSnapshotId])
        throw new ArgumentException("Use --rebuild-workflow-control SNAPSHOT_ID for an existing scoped snapshot.");
    using var activity = new Activity("analytics.workflow-control-rebuild").Start();
    await using var scope = host.Services.CreateAsyncScope();
    if (!await scope.ServiceProvider.GetRequiredService<DailyAnalyticsProcessor>().RebuildWorkflowControlAsync(workflowSnapshotId))
        throw new InvalidOperationException("The pinned snapshot has no applicable complete Workflow Control Room mapping.");
    Console.WriteLine("Workflow Control Room aggregate verified for snapshot: " + workflowSnapshotId);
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
    else if (args is [var dayCommand, var dayText, "--cutoff", var cutoffText] &&
             dayCommand is "--process-day" or "--process-product-day" &&
             int.TryParse(dayText, CultureInfo.InvariantCulture, out var day) && day >= 2 &&
             DateOnly.TryParseExact(cutoffText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var cutoff))
    {
        var dataDirectory = builder.Configuration["DATA_DIR"]
            ?? throw new InvalidOperationException("DATA_DIR is required.");
        var active = await scope.ServiceProvider.GetRequiredService<ActiveConfigurationReader>().ReadAsync(day, default);
        projection = productDay
            ? (await processor.PrepareProductAsync(dataDirectory, day, cutoff, active)).Projection
            : (await processor.PrepareAsync(dataDirectory, day, cutoff, active)).Projection;
    }
    else
    {
        throw new ArgumentException("Use --process-product-day N --cutoff yyyy-MM-dd for registry-only product execution, --process-day for the legacy development profile, or --replay-snapshot SNAPSHOT_ID.");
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
