using System.Globalization;
using System.Text.RegularExpressions;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal static partial class ExplicitQuestionPeriod
{
    internal static QuestionDateBounds? Resolve(string text, DateOnly today)
    {
        var normalized = string.Concat(text.Select(character => character switch
        {
            >= '۰' and <= '۹' => (char)('0' + character - '۰'),
            >= '٠' and <= '٩' => (char)('0' + character - '٠'),
            '\u200c' or '\u0654' => ' ',
            'ۀ' => 'ه',
            'ي' => 'ی',
            _ => character
        }));
        normalized = string.Join(' ', normalized.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Replace("هفته ی ", "هفته ", StringComparison.Ordinal);
        var dates = IsoDate().Matches(normalized);
        if (dates.Count == 2 && BoundedDates().Match(normalized) is { Success: true } range &&
            HasSingleInterval(normalized, range) &&
            TryDate(range.Groups["from"].Value, out var from) &&
            TryDate(range.Groups["through"].Value, out var through) && from <= through)
            return new(from, through);

        if (dates.Count == 1 && SingleDate().Match(normalized) is { Success: true } day &&
            HasSingleInterval(normalized, day) &&
            TryDate(day.Groups["date"].Value, out var date))
            return new(date, date);

        if (dates.Count == 0 && PreviousWeek().Match(normalized) is { Success: true } week &&
            HasSingleInterval(normalized, week))
        {
            var start = CalendarWeekSelection.StartOfWeek(today);
            return new(start.AddDays(-7), start.AddDays(-1));
        }

        return null;
    }

    private static bool HasSingleInterval(string text, Match interval) =>
        !OtherTimeReference().IsMatch(text.Remove(interval.Index, interval.Length));

    private static bool TryDate(string value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private const string Date = @"(?<![0-9])(?:19|20)[0-9]{2}-[0-9]{2}-[0-9]{2}(?![0-9])";

    [GeneratedRegex(Date, RegexOptions.CultureInvariant)]
    private static partial Regex IsoDate();

    [GeneratedRegex(@"\bاز\s+(?:تاریخ\s+)?(?<from>" + Date + @")\s+تا\s+(?:تاریخ\s+)?(?<through>" + Date + ")", RegexOptions.CultureInvariant)]
    private static partial Regex BoundedDates();

    [GeneratedRegex(@"\bدر\s+تاریخ\s+(?<date>" + Date + ")", RegexOptions.CultureInvariant)]
    private static partial Regex SingleDate();

    [GeneratedRegex(@"(?:^|\bهدف\s+|\bدر\s+)هفته\s+(?:پیش|قبل|گذشته)\b(?!\s+رو\b)", RegexOptions.CultureInvariant)]
    private static partial Regex PreviousWeek();

    [GeneratedRegex(@"\b(?:از\s+تاریخ|تا|امروز|دیروز|فردا|هفته|ماه|سال)\b|[0-9]", RegexOptions.CultureInvariant)]
    private static partial Regex OtherTimeReference();
}
