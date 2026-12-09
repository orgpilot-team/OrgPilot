using System.Text.Json;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record RegisteredMetricSelection(string ScopeId, IReadOnlyList<string> Measures,
    DateOnly PeriodStart, DateOnly PeriodEnd, string? DimensionType, string? DimensionValue, int Limit)
{
    internal const int MaximumRecords = 20;
    internal const int DashboardMaximumRecords = 31;

    // Set only by the authenticated product read path, never by Agent input parsing.
    internal bool DashboardRead { get; init; }
    internal DateOnly? BeforePeriod { get; init; }
    internal string? AfterDimensionValue { get; init; }

    internal bool IsValid() =>
        !string.IsNullOrWhiteSpace(ScopeId) && ScopeId.Length <= 100 &&
        Measures.Count > 0 && Measures.All(measure => !string.IsNullOrWhiteSpace(measure) && measure.Length <= 100) &&
        Measures.Distinct(StringComparer.Ordinal).Count() == Measures.Count &&
        PeriodStart <= PeriodEnd && Limit > 0 && Limit <= (DashboardRead ? DashboardMaximumRecords : MaximumRecords) &&
        (!DashboardRead || Measures.Count == 1) &&
        (BeforePeriod is null ? AfterDimensionValue is null :
            DashboardRead && BeforePeriod >= PeriodStart && BeforePeriod <= PeriodEnd &&
            (DimensionType is null ? AfterDimensionValue is null :
                !string.IsNullOrWhiteSpace(AfterDimensionValue) && AfterDimensionValue.Length <= 200 &&
                (DimensionValue is null || DimensionValue == AfterDimensionValue))) &&
        DimensionType is null or "channel" or "category" or "city" &&
        (DimensionValue is null || DimensionType is not null && !string.IsNullOrWhiteSpace(DimensionValue));
}

// Backend-only values with the source identities needed for cumulative input provenance.
internal sealed record VerifiedMetricEvidence(AuthorizedReportMetric Metric, IReadOnlyList<string> Dependencies);

internal sealed record RegisteredMetricRead(Guid QueryId, string Outcome,
    IReadOnlyList<VerifiedMetricEvidence> Rows, bool Truncated)
{
    internal string ReceiptHash => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new { Rows, Truncated })));
}
