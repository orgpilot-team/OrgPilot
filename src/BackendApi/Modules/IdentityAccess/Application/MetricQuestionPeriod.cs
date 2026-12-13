namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record MetricQuestionPeriod(DateOnly From, DateOnly Through)
{
    internal static MetricQuestionPeriod? FromQuery(AdHocEvidenceQuery query)
    {
        DateOnly? from = null, through = null;
        foreach (var filter in query.Filters.Where(filter => filter.Column == "period"))
        {
            var value = (DateOnly)filter.Value;
            if (filter.Operator == ">" && value == DateOnly.MaxValue ||
                filter.Operator == "<" && value == DateOnly.MinValue)
                return null;

            if (filter.Operator is "=" or ">=" or ">")
            {
                var lower = filter.Operator == ">" ? value.AddDays(1) : value;
                from = from is null || lower > from ? lower : from;
            }
            if (filter.Operator is "=" or "<=" or "<")
            {
                var upper = filter.Operator == "<" ? value.AddDays(-1) : value;
                through = through is null || upper < through ? upper : through;
            }
        }

        return from is { } first && through is { } last && first <= last ? new(first, last) : null;
    }
}

internal sealed record MetricQuestionRead(MetricQuestionPeriod? Period, DateOnly? Cutoff,
    bool CompareTarget, int ComparableCount, bool ChartRowsUnavailable);

internal enum MetricQuestionReadMode
{
    None,
    Observations,
    Target,
    CalendarWeekTarget
}

internal sealed class BoundedEvidenceReadException(string message) : Exception(message);
