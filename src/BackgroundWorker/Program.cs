using System.Diagnostics;
using System.Globalization;
using OrgPilot.BackgroundWorker.Persistence;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Observability;
using OrgPilot.Foundation.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var smokeOnly = args is ["--smoke"];
var migrate = args is ["--migrate"];
var processDay = args.FirstOrDefault() == "--process-day";
var replaySnapshot = args.FirstOrDefault() == "--replay-snapshot";
var builder = Host.CreateApplicationBuilder(smokeOnly || migrate || processDay || replaySnapshot ? [] : args);
builder.Services.AddFoundationObservability(builder.Logging, builder.Configuration, "orgpilot-background-worker");
builder.Services.AddFoundationPersistence(builder.Configuration);
builder.Services.AddProtectedArchive(builder.Configuration);
builder.Services.AddStage2Processing(builder.Configuration.GetConnectionString("Product")!);

using var host = builder.Build();
if (migrate)
{
    await using var migrationScope = host.Services.CreateAsyncScope();
    await migrationScope.ServiceProvider.GetRequiredService<Stage2DbContext>().Database.MigrateAsync();
    return;
}
if (processDay || replaySnapshot)
{
    using var activity = new Activity("stage2.product-day").Start();
    await using var scope = host.Services.CreateAsyncScope();
    var processor = scope.ServiceProvider.GetRequiredService<Stage2DayProcessor>();
    ProjectionData projection;
    if (args is ["--replay-snapshot", var snapshotId])
        projection = await processor.ReloadAsync(snapshotId);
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
        throw new ArgumentException("Use --process-day N --cutoff yyyy-MM-dd or --replay-snapshot SNAPSHOT_ID.");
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
        throw new InvalidOperationException("Worker cannot connect to the product database.");

    await ArchiveSmokeCheck.RunAsync(builder.Configuration["Archive:RootPath"]!);
    logger.LogInformation("Worker foundation ready: database and archive checks passed.");
}

if (smokeOnly)
    await host.StopAsync();
else
    await host.WaitForShutdownAsync();
