namespace OrgPilot.BackendApi.Modules.Configuration;

// Reuse the deployment's existing product calendar configuration. An absent
// first business day never becomes an inferred ordinal or a Replay date.
internal static class ProductBusinessCalendar
{
    internal static (DateTimeOffset Now, DateOnly Today, int? Day) Resolve(IConfiguration configuration,
        TimeProvider time)
    {
        var now = time.GetUtcNow();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["DecisionFollowUp:TimeZone"] ?? "Asia/Tehran");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var day = configuration.GetValue<DateOnly?>("DecisionFollowUp:FirstBusinessDay") is { } first
            ? today.DayNumber - first.DayNumber + 1
            : (int?)null;
        return (now, today, day);
    }
}
