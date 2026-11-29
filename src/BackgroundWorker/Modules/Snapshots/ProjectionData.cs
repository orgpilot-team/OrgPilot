using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.Foundation.Archive;

namespace OrgPilot.BackgroundWorker.Modules.Snapshots;

public sealed class ProjectionData
{
    private readonly IReadOnlyDictionary<string, List<SortedDictionary<string, object?>>> _tables;
    private readonly ConcurrentDictionary<string, string> _queryInputs = new(StringComparer.Ordinal);
    public static IReadOnlyList<SourceTable> Tables
    {
        get;
    } = Array.AsReadOnly<SourceTable>(
    [
        .. CanonicalTables.Sources.Select(source => source.Name == "crm_lead_events"
            ? source with { Columns = [.. source.Columns, new("drop_day", "numeric", "NUMERIC")] }
            : source),
        CanonicalTables.Table("cal", "d:d day_idx:n jdate jmonth day_in_month:n mdays:n iwd:n is_holiday:n"),
        CanonicalTables.Table("monthly_targets", "jmonth scope target_million_toman:n")
    ]);

    public DailySnapshot Snapshot
    {
        get;
    }
    public string Json
    {
        get;
    }
    public string Hash
    {
        get;
    }
    internal IReadOnlyDictionary<DateOnly, int> MonthStarts
    {
        get;
    }
    internal IReadOnlySet<DateOnly> OfficialHolidays
    {
        get;
    }

    private ProjectionData(DailySnapshot snapshot, IReadOnlyDictionary<string, List<SortedDictionary<string, object?>>> tables)
    {
        Snapshot = snapshot;
        _tables = tables;
        Json = JsonSerializer.Serialize(tables);
        Hash = IntakeFingerprint.Of(Json);
        MonthStarts = tables["cal"].ToDictionary(
            row => DateOnly.ParseExact((string)row["d"]!, "yyyy-MM-dd", CultureInfo.InvariantCulture),
            row => Convert.ToInt32(row["day_in_month"], CultureInfo.InvariantCulture));
        OfficialHolidays = tables["cal"].Where(row => Convert.ToInt32(row["is_holiday"], CultureInfo.InvariantCulture) == 1)
            .Select(row => DateOnly.ParseExact((string)row["d"]!, "yyyy-MM-dd", CultureInfo.InvariantCulture)).ToHashSet();
    }

    internal string InputFor(IReadOnlyList<string> sources)
    {
        // The registered translations declare their source dependencies.
        // Calendar and target tables are small and shared across the queries.
        var names = sources.Concat(new[] { "cal", "monthly_targets" })
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return _queryInputs.GetOrAdd(string.Join(',', names), _ =>
            JsonSerializer.Serialize(names.ToDictionary(name => name, name => _tables[name], StringComparer.Ordinal)));
    }

    public static Task<ProjectionData> CreateAsync(DailySnapshot snapshot, IProtectedFileArchive archive,
        CancellationToken cancellationToken = default)
    {
        var sources = snapshot.Versions.Sources
            ?? throw new InvalidDataException("Legacy snapshot requires explicit archived calendar and target references.");
        return CreateAsync(snapshot, archive, sources.Calendar, sources.MonthlyTargets, cancellationToken);
    }

    public static async Task<ProjectionData> CreateAsync(DailySnapshot snapshot, IProtectedFileArchive archive,
        ArchiveReference calendar, ArchiveReference monthlyTargets, CancellationToken cancellationToken = default)
    {
        if (snapshot.Versions.Calendar != calendar.Sha256 ||
            (snapshot.Versions.MonthlyTargets ?? snapshot.Versions.Configuration) != monthlyTargets.Sha256 ||
            (snapshot.Versions.Sources is { } sources &&
             (calendar != sources.Calendar || monthlyTargets != sources.MonthlyTargets)))
        {
            throw new InvalidDataException("Calendar or baseline target version is not pinned by the snapshot.");
        }

        var rows = Tables.ToDictionary(t => t.Name, _ => new List<SortedDictionary<string, object?>>(), StringComparer.Ordinal);
        foreach (var fact in snapshot.Facts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var values = JsonSerializer.Deserialize<SortedDictionary<string, object?>>(fact.ValuesJson)
                ?? throw new InvalidDataException("Invalid canonical fact.");
            if (fact.Source == "crm_lead_events")
            {
                values["drop_day"] = fact.DropDay;
            }

            rows[fact.Source].Add(values);
        }
        rows["cal"] = await ReadConfigAsync(archive, calendar, Tables.Single(t => t.Name == "cal"), cancellationToken);
        rows["cal"] = rows["cal"].Where(r => DateOnly.ParseExact((string)r["d"]!, "yyyy-MM-dd",
            CultureInfo.InvariantCulture) <= snapshot.Cutoff).OrderBy(r => (string)r["d"]!, StringComparer.Ordinal).ToList();
        if (snapshot.ReportDay > 1 && (rows["cal"].Count != snapshot.ReportDay - 1 ||
            !rows["cal"].Select(r => Convert.ToInt32(r["day_idx"], CultureInfo.InvariantCulture))
                .SequenceEqual(Enumerable.Range(1, snapshot.ReportDay - 1)) ||
            (string)rows["cal"][^1]["d"]! != snapshot.Cutoff.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))
        {
            throw new InvalidDataException("Calendar and report cutoff disagree.");
        }

        rows["monthly_targets"] = await ReadConfigAsync(archive, monthlyTargets,
            Tables.Single(t => t.Name == "monthly_targets"), cancellationToken);
        var relevantMonths = rows["cal"].Select(r => (string)r["jmonth"]!).ToHashSet(StringComparer.Ordinal);
        rows["monthly_targets"] = rows["monthly_targets"].Where(r => relevantMonths.Contains((string)r["jmonth"]!))
            .OrderBy(r => (string)r["jmonth"]!, StringComparer.Ordinal)
            .ThenBy(r => (string)r["scope"]!, StringComparer.Ordinal).ToList();
        return new(snapshot, rows);
    }

    private static async Task<List<SortedDictionary<string, object?>>> ReadConfigAsync(IProtectedFileArchive archive,
        ArchiveReference reference, SourceTable table, CancellationToken cancellationToken)
    {
        await using var stream = await archive.OpenVerifiedAsync(reference, cancellationToken);
        using var parser = new TextFieldParser(stream, new UTF8Encoding(false, true), false, true);
        parser.SetDelimiters(",");
        parser.HasFieldsEnclosedInQuotes = true;
        parser.TrimWhiteSpace = false;
        var header = parser.ReadFields() ?? throw new InvalidDataException("Missing configuration header.");
        header[0] = header[0].TrimStart('\uFEFF');
        if (table.Name == "cal")
        {
            header = header.Select(n => n == "date" ? "d" : n).ToArray();
        }

        var names = table.Columns.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        if (header.Length != names.Count || !names.SetEquals(header))
        {
            throw new InvalidDataException("Unexpected configuration schema.");
        }

        var rows = new List<SortedDictionary<string, object?>>();
        while (!parser.EndOfData)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fields = parser.ReadFields() ?? throw new InvalidDataException("Malformed configuration row.");
            if (fields.Length != header.Length)
            {
                throw new InvalidDataException("Malformed configuration row.");
            }

            var row = new SortedDictionary<string, object?>(StringComparer.Ordinal);
            for (var i = 0; i < header.Length; i++)
            {
                var column = table.Columns.Single(c => c.Name == header[i]);
                row.Add(column.Name, column.PostgreSqlType == "numeric"
                    ? decimal.Parse(fields[i], NumberStyles.Number, CultureInfo.InvariantCulture)
                    : fields[i]);
            }
            rows.Add(row);
        }
        return rows;
    }

}
