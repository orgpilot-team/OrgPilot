using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Snapshots;

namespace OrgPilot.BackgroundWorker.Modules.Kpi;

public sealed record KpiPoint(DateOnly Date, string? Dimension, decimal? Value, string Status = "available");
public sealed record KpiRun(string QueryId, string SnapshotId, string DefinitionId, string KpiId,
    string Unit, int? Precision, string ProjectionHash, string Sql, IReadOnlyList<KpiPoint> Points,
    string ResultHash);

public static class KpiQuery
{
    public static KpiRun CreateRun(ProjectionData data, KpiDefinition definition, IReadOnlyList<KpiPoint> raw)
    {
        var monthStarts = data.MonthStarts;
        var points = raw.Select(p => IsIncomplete(data, definition, p.Date, monthStarts)
            ? p with
            {
                Value = null,
                Status = "data_unavailable"
            }
            : p.Value is null ? p with
            {
                Status = "no_population"
            } : p).ToList();
        // A missing source must never disappear merely because its SQL produced no row.
        foreach (var day in monthStarts.Keys.Order())
        {
            if (!points.Any(p => p.Date == day) && IsIncomplete(data, definition, day, monthStarts))
            {
                points.Add(new(day, null, null, "data_unavailable"));
            }
        }

        var sorted = points.OrderBy(p => p.Date).ThenBy(p => p.Dimension, StringComparer.Ordinal).ToArray();
        return new(IntakeFingerprint.Of(new
        {
            data.Snapshot.Id,
            Definition = definition.Id,
            data.Hash
        }),
            data.Snapshot.Id, definition.Id, definition.KpiId, definition.Unit, definition.Precision,
            data.Hash, definition.PostgreSql, sorted, IntakeFingerprint.Of(sorted));
    }

    private static bool IsIncomplete(ProjectionData data, KpiDefinition definition, DateOnly date,
        IReadOnlyDictionary<DateOnly, int> monthStarts)
    {
        var start = definition.Window switch
        {
            KpiWindow.Rolling7 => date.AddDays(-6),
            KpiWindow.Rolling30 => date.AddDays(-29),
            KpiWindow.History => DateOnly.MinValue,
            KpiWindow.MonthToDate => monthStarts.TryGetValue(date, out var dayOfMonth)
                ? date.AddDays(1 - dayOfMonth) : date,
            _ => date
        };
        return data.Snapshot.Issues.Any(i => (i.Type is "missing" or "invalid") &&
            definition.Dependencies.Contains(i.Source) &&
            (i.EffectiveDate is null || i.EffectiveDate >= start && i.EffectiveDate <= date));
    }

}
