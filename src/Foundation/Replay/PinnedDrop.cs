using System.Globalization;
using OrgPilot.Foundation.Archive;

namespace OrgPilot.Foundation.Replay;

public sealed record PinnedDrop(int Day, ArchiveReference Manifest, IReadOnlyDictionary<string, ArchiveReference> Sources)
{
    private static readonly string[] DailySources =
    [
        "crm_lead_events", "crm_leads", "csat", "mkt_daily", "order_events", "orders", "staff_availability",
        "task_events", "tasks", "ticket_events", "tickets", "web_sessions"
    ];

    public static IReadOnlyList<string> ExpectedSources(int day) =>
        day == 0 ? ["crm_lead_events", "crm_leads"] : Array.AsReadOnly(DailySources);

    public static async Task<PinnedDrop> PinAsync(string dataDirectory, int day, IProtectedFileArchive archive,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(day);
        var folder = Path.Combine(dataDirectory, "drops", $"day_{day.ToString("D3", CultureInfo.InvariantCulture)}");
        var manifest = await StoreAsync(Path.Combine(folder, "manifest.json"), archive, cancellationToken);
        var sources = new SortedDictionary<string, ArchiveReference>(StringComparer.Ordinal);
        foreach (var source in ExpectedSources(day))
        {
            var file = Path.Combine(folder, source + ".csv");
            if (File.Exists(file))
            {
                sources.Add(source, await StoreAsync(file, archive, cancellationToken));
            }
        }

        return new(day, manifest, sources);
    }

    public static async Task<ArchiveReference> StoreAsync(string path, IProtectedFileArchive archive,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await archive.StoreAsync(stream, cancellationToken);
    }
}
