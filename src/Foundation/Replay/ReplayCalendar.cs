using System.Globalization;
using Microsoft.VisualBasic.FileIO;

namespace OrgPilot.Foundation.Replay;

public sealed record ReplayCalendar(string ReplayId, DateOnly FirstBusinessDay, int LastDropDay)
{
    public DateOnly CutoffFor(int dropDay)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(dropDay);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(dropDay, LastDropDay);
        return FirstBusinessDay.AddDays(dropDay - 1);
    }

    public static ReplayCalendar Read(string id, Stream stream)
    {
        using var parser = new TextFieldParser(stream);
        parser.SetDelimiters(",");
        var header = parser.ReadFields() ?? throw new InvalidDataException("Replay calendar has no header.");
        var dateColumn = Array.IndexOf(header, "date");
        var dayColumn = Array.IndexOf(header, "day_idx");
        if (dateColumn < 0 || dayColumn < 0)
        {
            throw new InvalidDataException("Replay calendar requires date and day_idx.");
        }

        var dates = new SortedDictionary<int, DateOnly>();
        while (!parser.EndOfData)
        {
            var row = parser.ReadFields();
            if (row is null || row.Length != header.Length ||
                !int.TryParse(row[dayColumn], CultureInfo.InvariantCulture, out var day) || day < 1 ||
                !DateOnly.TryParseExact(row[dateColumn], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date) || !dates.TryAdd(day, date))
            {
                throw new InvalidDataException("Invalid or duplicate replay calendar day.");
            }
        }

        if (!dates.TryGetValue(1, out var first) || dates.Any(pair => pair.Key > dates.Count ||
            pair.Value != first.AddDays(pair.Key - 1)))
        {
            throw new InvalidDataException("Replay calendar days must be consecutive from day 1.");
        }

        return new(id, first, dates.Count);
    }
}
