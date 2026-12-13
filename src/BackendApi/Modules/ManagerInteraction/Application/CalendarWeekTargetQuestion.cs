namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal static class CalendarWeekTargetQuestion
{
    private static readonly string[] ComparisonTerms =
        ["فاصله", "انحراف", "عقب", "نرسید", "تحقق", "مقایسه", "کمتر", "بالاتر"];

    internal static bool Matches(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 4000)
        {
            return false;
        }

        var normalized = string.Join(' ', text.Replace('\u200c', ' ').Replace('\u0654', ' ')
            .Replace('ي', 'ی').Replace('ك', 'ک').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return (normalized.Contains("این هفته", StringComparison.Ordinal) ||
                normalized.Contains("هفته جاری", StringComparison.Ordinal)) &&
            normalized.Contains("هدف", StringComparison.Ordinal) &&
            ComparisonTerms.Any(term => normalized.Contains(term, StringComparison.Ordinal));
    }
}
