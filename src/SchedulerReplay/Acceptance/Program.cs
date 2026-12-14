using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OrgPilot.Acceptance;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Persistence;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Replay;

if (args is ["--check-product-threshold-lifecycle", "--isolated-http-fixture"])
{
    await ProductThresholdLifecycleChecks.RunAsync(Required("ConnectionStrings__Product"));
    return 0;
}

if (args is ["--check-chart-presentation"])
{
    ChartPresentationChecks.Run();
    return 0;
}

if (args is ["--check-dev-dataset"])
{
    return await DevDatasetChecks.RunAsync(Required("DATA_DIR"), Required("Archive__RootPath"));
}

if (args is ["--check-workflow-browser-fixture", "--isolated-empty-database"])
{
    await WorkflowBrowserFixtureChecks.RunAsync(Required("DATA_DIR"), Required("Archive__RootPath"),
        Required("ConnectionStrings__Product"), Required("ConnectionStrings__Parity"),
        Required("ConnectionStrings__Configuration"), Required("ConnectionStrings__EvidenceFixture"));
    return 0;
}

if (args is ["--complete-browser-job", "--isolated-https-fixture", var jobKind, var jobId])
{
    try
    {
        await BrowserJobCompletionChecks.RunAsync(jobKind, jobId, Required("ConnectionStrings__Product"),
            Required("ConnectionStrings__AgentRuntime"), Required("ConnectionStrings__EvidenceFixture"),
            Required("Archive__RootPath"), Required("DATA_DIR"), Required("OUTPUT_DIR"));
        return 0;
    }
    catch (Exception exception)
    {
        // Never emit provider requests, evidence, credentials or raw DB exceptions.
        Console.Error.WriteLine("FAIL Browser fixture " + exception.GetType().Name +
            (exception is Npgsql.PostgresException pg ? " SQLSTATE " + pg.SqlState : ""));
        return 1;
    }
}

if (args is ["--check-restatement-rebuild"])
{
    await RestatementRebuildChecks.RunAsync(Required("DATA_DIR"), Required("Archive__RootPath"),
        Required("ConnectionStrings__Product"), Required("ConnectionStrings__Parity"),
        Required("ConnectionStrings__Configuration"));
    return 0;
}

if (args is ["--check-daily-analytics-rules"])
{
    return DailyAnalyticsRuleChecks.Run();
}

if (args is ["--check-submission-export"])
{
    await SubmissionExportChecks.RunAsync(Required("DATA_DIR"));
    return 0;
}

if (args is ["--check-decision-effects"])
{
    DecisionEffectChecks.Run();
    return 0;
}

if (args is ["--check-document-parser"])
{
    await DocumentParserChecks.RunAsync();
    return 0;
}

if (args is ["--check-question-answer"])
{
    QuestionAnswerChecks.Run(Required("DATA_DIR"));
    return 0;
}

if (args is ["--check-decision-review"])
{
    DecisionReviewChecks.Run();
    return 0;
}

if (args is ["--check-home-decisions", "--isolated-database"])
{
    await HomeDecisionReadChecks.RunAsync(Required("ConnectionStrings__Configuration"));
    return 0;
}

if (args is ["--check-report-writer"])
{
    ReportReviewBindingChecks.Run();
    return 0;
}

if (args is ["--check-report-escalation"])
{
    await ReportEscalationChecks.RunAsync(Required("DATA_DIR"));
    return 0;
}

if (args is ["--check-manager-report-persistence"])
{
    await ManagerReportPersistenceChecks.RunAsync(Required("ConnectionStrings__Product"),
        Required("ConnectionStrings__Parity"));
    return 0;
}

if (args is ["--check-kpi-sql"])
{
    await KpiSqlChecks.RunAsync(Required("ConnectionStrings__Product"));
    return 0;
}

if (args is ["--check-scoped-evidence", var salesSnapshot, var workloadSnapshot, var latestSnapshot])
{
    await ScopedEvidenceChecks.RunAsync(Required("ConnectionStrings__Configuration"), Required("ConnectionStrings__Parity"),
        salesSnapshot, workloadSnapshot, latestSnapshot);
    return 0;
}

if (args is ["--check-manager-identity"])
{
    await ManagerIdentityChecks.RunAsync();
    return 0;
}

if (args is ["--check-extended-evidence"] or ["--check-home-evidence", "--isolated-empty-database"])
{
    await ExtendedEvidenceChecks.RunAsync(Required("ConnectionStrings__Configuration"),
        Required("ConnectionStrings__EvidenceFixture"), Required("Archive__RootPath"),
        Required("DATA_DIR"), Required("ConnectionStrings__Product"), Environment.GetEnvironmentVariable("Backend__BaseUrl"),
        homeOnly: args.Length == 2);
    return 0;
}

if (args is ["--check-product-replay-selection"])
{
    ProductReplaySelectionChecks.Run();
    return 0;
}

if (args is ["--check-command-authorization"])
{
    await CommandAuthorizationChecks.RunAsync();
    return 0;
}

if (args is ["--check-audit-trail"])
{
    await AuditTrailChecks.RunAsync(Required("ConnectionStrings__Configuration"), Required("ConnectionStrings__Parity"));
    return 0;
}

if (args is ["--check-schema-adoption-upgrade", "--isolated-empty-database"])
{
    await MigrationReconciliationChecks.RunAsync(Required("ConnectionStrings__SchemaUpgrade"), adoptionUpgrade: true);
    return 0;
}

if (args is ["--check-migrations"])
{
    await MigrationReconciliationChecks.RunAsync(Required("ConnectionStrings__Parity"));
    return 0;
}

if (args is ["--check-agent-job-gateway", "--isolated-empty-database"])
{
    await AgentJobGatewayChecks.RunAsync(Required("ConnectionStrings__Configuration"),
        Required("ConnectionStrings__Parity"), Required("ConnectionStrings__AgentRuntime"));
    return 0;
}

if (args is ["--check-first-install-storage", "--isolated-empty-database"])
{
    await FirstInstallChecks.RunAsync(Required("ConnectionStrings__Configuration"));
    return 0;
}

if (args is ["--check-first-install-recovery", "--isolated-empty-database"])
{
    var settings = ProductLoginOptions.Read(new ConfigurationBuilder().AddEnvironmentVariables().Build()
        .GetSection("ProductLogin"), development: true);
    await FirstInstallChecks.RunAsync(Required("ConnectionStrings__Product"), settings);
    return 0;
}

if (args is ["--check-account-provisioning"])
{
    await AccountProvisioningChecks.RunAsync();
    return 0;
}

if (args is ["--check-performance", var snapshotId])
{
    return await DailyKpiPerformanceChecks.RunAsync(Required("DATA_DIR"), Required("Archive__RootPath"),
        Required("ConnectionStrings__Product"), snapshotId);
}

var checkConfiguration = args.LastOrDefault() == "--check-configuration";
if (checkConfiguration)
{
    args = args[..^1];
}

if (args is not ["--report-day", var reportDayText, "--cutoff", var cutoffText] ||
    !int.TryParse(reportDayText, CultureInfo.InvariantCulture, out var reportDay) || reportDay < 2 ||
    !DateOnly.TryParseExact(cutoffText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var cutoff))
{
    Console.Error.WriteLine("Usage: --report-day N --cutoff yyyy-MM-dd [--check-configuration] | --check-dev-dataset | --check-chart-presentation | "
        + "--check-workflow-browser-fixture --isolated-empty-database | --check-restatement-rebuild | --check-daily-analytics-rules | --check-submission-export | --check-decision-effects | "
        + "--check-document-parser | --check-question-answer | --check-decision-review | --check-report-writer | "
        + "--check-report-escalation | "
        + "--check-manager-report-persistence | --check-kpi-sql | "
        + "--check-manager-identity | --check-account-provisioning | --check-extended-evidence | "
        + "--check-first-install-storage --isolated-empty-database | "
        + "--check-first-install-recovery --isolated-empty-database | "
        + "--check-migrations | --check-schema-adoption-upgrade --isolated-empty-database | "
        + "--check-command-authorization | --check-audit-trail | "
        + "--check-scoped-evidence SALES_SNAPSHOT WORKLOAD_SNAPSHOT LATEST_SNAPSHOT | "
        + "--check-performance SNAPSHOT_ID");
    return 2;
}

static string Required(string name) => Environment.GetEnvironmentVariable(name)
    ?? throw new InvalidOperationException($"Missing environment variable {name}.");

var dataDirectory = Required("DATA_DIR");
var archive = new FileSystemArchive(Required("Archive__RootPath"));
var workerConnection = Required("ConnectionStrings__Product");
var acceptanceConnection = Required("ConnectionStrings__Parity");
var configurationConnection = Required("ConnectionStrings__Configuration");
await KpiSqlChecks.RunAsync(workerConnection);
using var activity = new Activity("analytics.kpi-parity").Start();
await using var services = new ServiceCollection().AddDailyKpiProcessing(workerConnection)
    .AddSingleton<IProtectedFileArchive>(archive).BuildServiceProvider();
await using var scope = services.CreateAsyncScope();
var processor = scope.ServiceProvider.GetRequiredService<DailyKpiProcessor>();
var registry = scope.ServiceProvider.GetRequiredService<IKpiRegistry>();
var candidateQuery = scope.ServiceProvider.GetRequiredService<IKpiReadQuery>();
var calculator = scope.ServiceProvider.GetRequiredService<KpiCalculator>();
var configurationOptions = new DbContextOptionsBuilder<ConfigurationDbContext>();
ConfigurationDbContext.Configure(configurationOptions, configurationConnection);
await using var configurationDb = new ConfigurationDbContext(configurationOptions.Options);
var active = await scope.ServiceProvider.GetRequiredService<ActiveConfigurationReader>().ReadAsync(reportDay, default);
var prepared = await processor.PrepareAsync(dataDirectory, reportDay, cutoff, active);
var projection = prepared.Projection;
var snapshot = projection.Snapshot;
var versions = snapshot.Versions.KpiVersions!;
await using var viewStream = await archive.OpenVerifiedAsync(snapshot.Versions.Sources!.ReferenceViews);
using var viewReader = new StreamReader(viewStream, new UTF8Encoding(false, true));
await using var oracle = new SqliteReferenceOracle();
await oracle.InitializeAsync(projection, await viewReader.ReadToEndAsync());
// Check every baseline translation, plus any approved replacement pinned for this day.
var candidates = prepared.Baseline.ToDictionary(d => d.Id, StringComparer.Ordinal);
if (Environment.GetEnvironmentVariable("Replay__CommandProfile") is { Length: > 0 } profilePath)
{
    await using var profileStream = File.OpenRead(profilePath);
    var profile = await ReplayCommandProfile.ReadAsync(profileStream, default);
    await using var scriptStream = File.OpenRead(Path.Combine(dataDirectory, "manager_inputs", "scripted_inputs.json"));
    using var script = await JsonDocument.ParseAsync(scriptStream);
    if (!profile.MatchesScript(script.RootElement))
    {
        throw new InvalidDataException("The warning candidates do not match the evaluation script.");
    }

    foreach (var warning in profile.Grants.Select(grant => grant.Warning).OfType<ReplayWarningChange>())
    {
        var baseline = prepared.Baseline.Single(definition => definition.KpiId == warning.KpiId &&
            definition.EntityId == warning.EntityId && definition.Warn == warning.Previous);
        var revision = baseline with
        {
            Id = "",
            Warn = warning.Value
        };
        revision = revision with
        {
            Id = IntakeFingerprint.Of(revision)
        };
        await registry.RegisterAsync(revision);
        candidates.TryAdd(revision.Id, revision);
    }
}

foreach (var version in versions)
{
    if (!candidates.ContainsKey(version.DefinitionId))
    {
        candidates.Add(version.DefinitionId, await registry.ReadAsync(version.DefinitionId));
    }
}

var failed = 0;
KpiDefinition? fixtureDefinition = null;
ParityReceipt? fixtureReceipt = null;
foreach (var definition in candidates.Values.OrderBy(d => d.KpiId, StringComparer.Ordinal).ThenBy(d => d.Id, StringComparer.Ordinal))
{
    try
    {
        var expected = await oracle.QueryAsync(definition, cutoff);
        var actual = await candidateQuery.ExecuteCandidateAsync(projection, definition);
        var receipt = ParityCheck.Compare(projection, definition, expected, actual);
        await ParityCheck.PersistAsync(acceptanceConnection, receipt);
        Console.WriteLine($"{definition.KpiId}: {(receipt.Passed ? "PASS" : "FAIL")} {receipt.Id}");
        if (!receipt.Passed)
        {
            failed++;
        }
        else if (versions.Any(v => v.DefinitionId == definition.Id))
        {
            var run = await calculator.CalculateAsync(projection, definition.Id);
            if (run.ResultHash != KpiQuery.CreateRun(projection, definition, actual).ResultHash)
            {
                throw new InvalidDataException("Repeated PostgreSQL calculation did not reproduce the result.");
            }

            if (definition.KpiId == "K_ORG_ONTIME")
            {
                fixtureDefinition = definition;
                fixtureReceipt = receipt;
            }
        }
    }
    catch (Exception ex)
    {
        failed++;
        Console.Error.WriteLine($"{definition.KpiId}: {ex.GetType().Name}; acceptance or calculation failed.");
    }
}
if (checkConfiguration && failed == 0)
{
    await ConfigurationChecks.RunAsync(configurationDb, configurationConnection, reportDay,
        fixtureDefinition ?? throw new InvalidDataException("Configuration fixture KPI is absent."),
        fixtureReceipt ?? throw new InvalidDataException("Configuration fixture receipt is absent."), registry);
}

Console.WriteLine($"Snapshot: {snapshot.Id}; definitions: {candidates.Count}; failed: {failed}");
return failed == 0 ? 0 : 1;
