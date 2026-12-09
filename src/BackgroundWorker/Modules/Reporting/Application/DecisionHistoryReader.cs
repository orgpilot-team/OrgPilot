using System.Globalization;
using System.Text;
using Microsoft.VisualBasic.FileIO;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Modules.Workflows;
using OrgPilot.Foundation.Archive;

namespace OrgPilot.BackgroundWorker.Modules.Reporting;

public sealed record HistoricalDecision(string Id, DateOnly DecidedOn, string ManagerId, string ScopeId,
    string Action, string SourceRef);

public sealed class DecisionHistoryReader(IProtectedFileArchive archive)
{
    internal async Task<IReadOnlyList<HistoricalDecision>> ReadAsync(DailySnapshot snapshot,
        ReportOrganization organization, CancellationToken cancellationToken)
    {
        if (snapshot.Versions.Sources?.DecisionHistory is not { } source)
        {
            return [];
        }

        await using var stream = await archive.OpenVerifiedAsync(source, cancellationToken);
        using var reader = new TextFieldParser(stream, new UTF8Encoding(false, true), false, true);
        reader.SetDelimiters(",");
        reader.TrimWhiteSpace = false;
        var header = reader.ReadFields() ?? throw new InvalidDataException("The decision history header is missing.");
        header[0] = header[0].TrimStart('\uFEFF');
        string[] columns = ["decision_id", "decided_day", "decided_date", "manager_id", "signal_fa", "decision_fa",
            "success_criterion_fa", "outcome_fa"];
        if (!header.SequenceEqual(columns))
        {
            throw new InvalidDataException("The decision history schema is invalid.");
        }

        var managers = organization.Managers.ToDictionary(manager => manager.Id, StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var results = new List<HistoricalDecision>();
        while (!reader.EndOfData)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = reader.ReadFields();
            if (row is null || row.Length != columns.Length || row[0].Length is < 1 or > 100 || !ids.Add(row[0]) ||
                !int.TryParse(row[1], NumberStyles.None, CultureInfo.InvariantCulture, out var day) || day < 1 ||
                !DateOnly.TryParseExact(row[2], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None,
                    out var decidedOn) || string.IsNullOrWhiteSpace(row[5]) || row[5].Length > 2000)
            {
                throw new InvalidDataException("The decision history row is malformed or duplicated.");
            }

            if (day < snapshot.ReportDay && decidedOn <= snapshot.Cutoff &&
                managers.TryGetValue(row[3], out var manager))
            {
                // Preserve the historical action as source evidence. The legacy
                // prose does not establish an actual execution time or KPI effect.
                results.Add(new(row[0], decidedOn, manager.Id, manager.ScopeId, row[5],
                    "archive-" + source.Sha256));
            }
        }

        return results.OrderBy(item => item.DecidedOn).ThenBy(item => item.Id, StringComparer.Ordinal).ToArray();
    }
}
