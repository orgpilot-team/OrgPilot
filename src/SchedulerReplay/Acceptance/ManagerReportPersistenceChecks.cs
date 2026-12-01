using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Reporting;
using OrgPilot.BackgroundWorker.Modules.Signals;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Modules.Workflows;
using OrgPilot.BackgroundWorker.Persistence;

namespace OrgPilot.Acceptance;

internal static class ManagerReportPersistenceChecks
{
    public static async Task RunAsync(string workerConnection, string fixtureConnection)
    {
        await using var services = new ServiceCollection().AddDailyAnalyticsProcessing(workerConnection)
            .BuildServiceProvider();
        var options = new DbContextOptionsBuilder<DailyAnalyticsDbContext>().UseNpgsql(fixtureConnection).Options;
        await using var fixture = new DailyAnalyticsDbContext(options);
        var result = CreateResult();
        var blockerId = result.Id + "-blocker";
        var failedReport = result.Reports[1];
        var failedManager = failedReport.Candidate.Scope.ManagerId;
        var firstTrace = ActivityTraceId.CreateRandom();
        var retryTrace = ActivityTraceId.CreateRandom();
        var snapshotPayload = JsonSerializer.Serialize(new
        {
            result.Cutoff,
            failedReport.Evidence.Versions
        });
        var passed = 0;
        await using (var transaction = await fixture.Database.BeginTransactionAsync())
        {
            await fixture.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO snapshots.snapshots ("Id", "ReportDay", "Payload", "TraceId")
                VALUES ({result.SnapshotId}, {result.ReportDay}, CAST({snapshotPayload} AS jsonb), '');
                INSERT INTO report_evidence.daily_results
                    ("Id", "SnapshotId", "PolicyVersion", "ReportDay", "Cutoff", "ContentHash", "TraceId")
                VALUES ({blockerId}, {result.SnapshotId}, {result.PolicyVersion}, {result.ReportDay}, {result.Cutoff}, '', '');
                INSERT INTO report_evidence.internal_reports
                    ("ResultId", "ManagerId", "ScopeId", "OrganizationVersion", "ReportId",
                     "EvidenceId", "Candidate", "Evidence", "TraceId")
                VALUES ({blockerId}, {failedManager}, 'fixture', 'fixture', {failedReport.Candidate.Id},
                    {blockerId}, jsonb_build_object(), jsonb_build_object(), {firstTrace.ToHexString()})
                """);
            await transaction.CommitAsync();
        }

        try
        {
            // A genuine PostgreSQL uniqueness failure on the middle manager must not poison the next transaction.
            IncompleteManagerReportsException failure;
            using (StartTrace(firstTrace))
            {
                failure = await RequireIncompleteAsync(services, result);
            }
            Check(failure.ResultId == result.Id &&
                failure.Failures.SequenceEqual([new(failedManager, "write-failed", false)]) &&
                failure.StageFailure == $"manager-reports-incomplete:{failedManager}=write-failed" && !failure.CanRetry &&
                !failure.Message.Contains(failedManager, StringComparison.Ordinal),
                "Only the failed manager is recorded as incomplete");

            var before = await ReadVersionsAsync(fixture, result.Id);
            Check(before.Length == 2 && before[0].StartsWith("M01:", StringComparison.Ordinal) &&
                before[1].StartsWith("M03:", StringComparison.Ordinal),
                "Reports before and after the failed manager committed");
            Check((await ReadTracesAsync(fixture, result.Id)).SequenceEqual(
                    [$"M01:{firstTrace}", $"M03:{firstTrace}"]),
                "The first successful report and evidence writes retain their operation trace");
            var fingerprint = await fixture.Database.SqlQuery<string>($"""
                SELECT "ContentHash" AS "Value" FROM report_evidence.daily_results WHERE "Id" = {result.Id}
                """).SingleAsync();
            Check(fingerprint == IntakeFingerprint.Of(result),
                "The shared result preserves the legacy full-result fingerprint during a partial write");
            await using (var readScope = services.CreateAsyncScope())
            {
                var state = await readScope.ServiceProvider.GetRequiredService<IDailyAnalyticsRunStore>()
                    .ReadStateAsync(result.Id, default);
                Check(state.ReportDay == result.ReportDay && state.Cutoff == result.Cutoff,
                    "The shared day remains readable during a partial write");
            }

            await fixture.Database.ExecuteSqlInterpolatedAsync($"""
                DELETE FROM report_evidence.daily_results WHERE "Id" = {blockerId}
                """);
            using (StartTrace(retryTrace))
            {
                await Task.WhenAll(SaveAsync(services, result), SaveAsync(services, result));
            }
            var after = await ReadVersionsAsync(fixture, result.Id);
            Check(after.Length == 3 && after[0] == before[0] && after[2] == before[1] &&
                after[1].StartsWith("M02:", StringComparison.Ordinal),
                "Concurrent retry fills the gap once and keeps successful rows unchanged");
            var traces = await ReadTracesAsync(fixture, result.Id);
            Check(traces.SequenceEqual([$"M01:{firstTrace}", $"M02:{retryTrace}", $"M03:{firstTrace}"]),
                "Only the recovered manager's evidence is correlated with the successful retry");

            foreach (var report in result.Reports)
            {
                var candidate = JsonSerializer.Serialize(report.Candidate);
                var evidence = JsonSerializer.Serialize(report.Evidence);
                var matching = await fixture.Database.SqlQuery<bool>($"""
                    SELECT EXISTS (
                        SELECT 1 FROM report_evidence.internal_reports
                        WHERE "ResultId" = {result.Id} AND "ManagerId" = {report.Candidate.Scope.ManagerId}
                            AND "ReportId" = {report.Candidate.Id} AND "EvidenceId" = {report.Evidence.Id}
                            AND "Candidate" = CAST({candidate} AS jsonb) AND "Evidence" = CAST({evidence} AS jsonb)
                    ) AS "Value"
                    """).SingleAsync();
                Check(matching, $"Manager {report.Candidate.Scope.ManagerId} has its pinned candidate and evidence");
            }

            await SaveAsync(services, result);
            Check((await ReadVersionsAsync(fixture, result.Id)).SequenceEqual(after) &&
                (await ReadTracesAsync(fixture, result.Id)).SequenceEqual(traces),
                "Repeating the completed write leaves all stored versions and trace IDs unchanged");

            await fixture.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE report_evidence.internal_reports SET "Evidence" = jsonb_build_object('mismatch', true)
                WHERE "ResultId" = {result.Id} AND "ManagerId" = {failedManager}
                """);
            var mismatch = await RequireIncompleteAsync(services, result);
            var afterMismatch = await ReadVersionsAsync(fixture, result.Id);
            Check(mismatch.Failures.SequenceEqual([new(failedManager, "content-mismatch", false)]) &&
                afterMismatch.Length == 3 && afterMismatch[0] == after[0] && afterMismatch[2] == after[2],
                "A mismatched stored evidence package is rejected and other reports stay unchanged");
        }
        finally
        {
            await fixture.Database.ExecuteSqlInterpolatedAsync($"""
                DELETE FROM report_evidence.daily_results WHERE "Id" IN ({result.Id}, {blockerId});
                DELETE FROM snapshots.snapshots WHERE "Id" = {result.SnapshotId}
                """);
        }

        Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");

        void Check(bool condition, string name)
        {
            if (!condition)
            {
                throw new InvalidOperationException(name);
            }

            passed++;
            Console.WriteLine($"PASS {name}");
        }
    }

    private static async Task SaveAsync(ServiceProvider services, DailyAnalyticsResult result)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IDailyAnalyticsRunStore>().SaveAsync(result, default);
    }

    private static async Task<IncompleteManagerReportsException> RequireIncompleteAsync(ServiceProvider services,
        DailyAnalyticsResult result)
    {
        try
        {
            await SaveAsync(services, result);
        }
        catch (IncompleteManagerReportsException ex)
        {
            return ex;
        }

        throw new InvalidOperationException("The manager report write failure was not reported.");
    }

    private static Task<string[]> ReadVersionsAsync(DailyAnalyticsDbContext fixture, string resultId) =>
        fixture.Database.SqlQuery<string>($"""
            SELECT "ManagerId" || ':' || xmin::text AS "Value"
            FROM report_evidence.internal_reports WHERE "ResultId" = {resultId}
            ORDER BY "ManagerId"
            """).ToArrayAsync();

    private static Task<string[]> ReadTracesAsync(DailyAnalyticsDbContext fixture, string resultId) =>
        fixture.Database.SqlQuery<string>($"""
            SELECT "ManagerId" || ':' || "TraceId" AS "Value"
            FROM report_evidence.internal_reports WHERE "ResultId" = {resultId}
            ORDER BY "ManagerId"
            """).ToArrayAsync();

    private static Activity StartTrace(ActivityTraceId traceId) =>
        new Activity("acceptance.manager-report-persistence").SetIdFormat(ActivityIdFormat.W3C)
            .SetParentId(traceId, ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded).Start();

    private static DailyAnalyticsResult CreateResult()
    {
        var id = $"manager-report-fixture-{Guid.NewGuid():N}";
        var cutoff = new DateOnly(2026, 9, 26);
        var snapshot = new DailySnapshot(IntakeFingerprint.Of(id + "-snapshot"), 67, cutoff,
            new("org-v1", "policy-v1", "kpis-v1", "config-v1", "calendar-v1", "priorities-v1"), ["batch"], [], []);
        var organization = new ReportOrganization(new(
            [new("ORG", null, "M01"), new("SUPPORT", "ORG", "M02"), new("SALES", "ORG", "M03")],
            [], [new("M01", "ORG"), new("M02", "SUPPORT"), new("M03", "SALES")], []));
        var definition = new KpiDefinition("definition", "sales", "SALES", "Sales", "count", 1, "threshold-v1",
            null, null, null, 0, null, "M03", 0, "", "", [], KpiWindow.Day, "dictionary");
        KpiPoint[] points = [new(cutoff, null, 17)];
        var run = new KpiRun("sales-query", snapshot.Id, definition.Id, definition.KpiId, definition.Unit,
            definition.Precision, "projection", "", points, IntakeFingerprint.Of(points));
        var signals = new SignalDay([], [], [], [], []);
        var reports = ReportEvidenceAssembler.Assemble(id, snapshot, organization, [],
            new Dictionary<string, KpiDefinition>(StringComparer.Ordinal) { [definition.KpiId] = definition },
            [run], [], signals, []);
        return new(id, snapshot.Id, null, "policy-v1", snapshot.ReportDay, cutoff, [], signals, reports);
    }
}
