using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal static class CalendarWeekTargetQuestion
{
    private static readonly string[] ComparisonTerms =
        ["فاصله", "انحراف", "عقب", "نرسید", "تحقق", "مقایسه", "کمتر", "بالاتر"];

    internal static bool MentionsTarget(string text) => text.Contains("هدف", StringComparison.Ordinal) ||
        text.Contains("target", StringComparison.OrdinalIgnoreCase);

    internal static MetricQuestionReadMode ReadMode(string text)
    {
        if (!MentionsTarget(text))
            return MetricQuestionReadMode.Observations;

        return text.Contains("هفته", StringComparison.Ordinal) || text.Contains("week", StringComparison.OrdinalIgnoreCase)
            ? MetricQuestionReadMode.CalendarWeekTarget : MetricQuestionReadMode.Target;
    }

    internal static DateOnly? ResolveAnchor(string? text, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 4000)
        {
            return null;
        }

        var normalized = string.Join(' ', text.Replace('\u200c', ' ').Replace('\u0654', ' ')
            .Replace('ۀ', 'ه').Replace('ي', 'ی').Replace('ك', 'ک').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Replace("هفته ی ", "هفته ", StringComparison.Ordinal);
        if (!MentionsTarget(normalized) ||
            !ComparisonTerms.Any(term => normalized.Contains(term, StringComparison.Ordinal)))
        {
            return null;
        }

        if (!(normalized.Contains("این هفته", StringComparison.Ordinal) ||
              normalized.Contains("هفته جاری", StringComparison.Ordinal)))
            return null;

        if (normalized.Contains("بازه", StringComparison.Ordinal) ||
            normalized.Contains(" از تاریخ ", StringComparison.Ordinal) ||
            normalized.Contains(" تا ", StringComparison.Ordinal) ||
            normalized.Contains("از این هفته", StringComparison.Ordinal) ||
            normalized.Contains("از هفته جاری", StringComparison.Ordinal) ||
            normalized.Replace("این هفته", "", StringComparison.Ordinal)
                .Replace("هفته جاری", "", StringComparison.Ordinal).Contains("هفته", StringComparison.Ordinal))
            return null;

        return today;
    }
}
