using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Reporting;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.ChartPresentation.Validation;

namespace OrgPilot.Acceptance;

internal static class ReportChartPolicyChecks
{
    internal static void Run()
    {
        void Check(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidDataException(message);
            }
        }
        var date = new DateOnly(2026, 9, 26);
        var definition = new KpiDefinition("def", "KPI", "unit", "فروش", "IRR", 1, "threshold",
            null, null, null, 0, null, "manager", 2, "", "", [], KpiWindow.Day, "dictionary");
        KpiPoint[] points = [new(date.AddDays(-30), null, 7m), new(date.AddDays(-1), null, 25.125m),
            new(date, null, null, "data_unavailable"), new(date.AddDays(1), null, 99m)];
        var run = new KpiRun("query", "snapshot", definition.Id, definition.KpiId, definition.Unit, definition.Precision,
            "projection", "", points, IntakeFingerprint.Of(points));
        var scope = new ReportScope("manager", "unit", "org");
        var evidence = new ReportEvidencePackage("evidence", "snapshot", scope,
            new PinnedVersions("org", "policy", "kpis", "config", "calendar", "priorities"), [], ["query"], [], [], [], []);
        var report = new InternalReport(new CanonicalReport("report", evidence.Id, 2, date, scope, [], [],
            [new ReportNumber(definition.KpiId, definition.Name, run.QueryId, definition.Id, definition.Unit,
                definition.Precision, null, null, "data_unavailable")], []), evidence);
        var definitions = new Dictionary<string, KpiDefinition> { [definition.KpiId] = definition };
        var result = ReportChartPolicy.Build(report, definitions, [run], new ChartPolicy());
        var chart = result.Charts.Single();
        Check(chart.SourceVersion == "report-version/report" && chart.SnapshotId == "snapshot" &&
            chart.Series[0].Points.Length == 2 && chart.Series[0].Points[0].Value == 25.125m &&
            chart.Series[0].Points[1].Value is null, "Report chart binds the actual pinned version and cutoff.");
        Check(ReportChartPolicy.Build(report, definitions, [run with { SnapshotId = "other" }],
            new ChartPolicy()).UnavailableCharts.Single().Code == "invalid_lineage", "A foreign snapshot cannot supply points.");
        Check(ReportChartPolicy.Build(report, definitions, [run with { ResultHash = "altered" }],
            new ChartPolicy()).Charts.IsEmpty, "An unverified result hash cannot supply points.");
        var foreign = new Dictionary<string, KpiDefinition> { [definition.KpiId] = definition with { EntityId = "other" } };
        Check(ReportChartPolicy.Build(report, foreign, [run], new ChartPolicy()).Charts.IsEmpty,
            "Initial chart selection does not cross scope.");
        Console.WriteLine("Report chart policy: 4 checks passed.");
    }
}
