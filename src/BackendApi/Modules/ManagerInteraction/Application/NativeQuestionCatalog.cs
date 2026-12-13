using System.Text.Json.Serialization;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

// Discovery metadata only: no values, SQL, ownership or new scope grants.
// Labels are untrusted user-configured data, not model instructions.
internal sealed record QuestionMetricOption(string Measure, string Label, string Unit,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DefinitionId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Window = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FavorableDirection = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? HasTarget = null);
internal sealed record QuestionDimensionCatalog(ScopedMetricDimension[] Items, bool Truncated);
internal sealed record QuestionMetricCatalog(QuestionMetricOption[] Items, bool Truncated,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] QuestionDimensionCatalog? Dimensions = null)
{
    internal static async Task<QuestionMetricCatalog> ReadVerifiedAsync(IQuestionEvidencePort query,
        EvidenceGrant grant, DateOnly cutoff, CancellationToken token)
    {
        const int limit = NativeQuestionCatalog.MaximumItems;
        var catalog = await query.ReadDashboardCatalogAsync(grant, token);
        var items = catalog.Take(limit).Select(definition => new QuestionMetricOption(
            definition.KpiId, definition.Label, definition.Unit, definition.DefinitionId, definition.Window,
            definition.Direction switch { 1 => "higher", -1 => "lower", _ => null },
            definition.Target is not null)).ToArray();
        var dimensions = await query.ReadQuestionDimensionsAsync(grant, cutoff, limit + 1, token);
        return new(items, catalog.Count > limit, new(dimensions.Take(limit).ToArray(), dimensions.Count > limit));
    }
}

internal static class NativeQuestionCatalog
{
    internal const int MaximumItems = 20;

    internal static async Task<QuestionMetricCatalog> ReadAsync(INativeKpiCatalogPort query, EvidenceGrant grant,
        CancellationToken token)
    {
        if (grant.Request.Resource != EvidenceResource.Metrics ||
            grant.Request.Purpose != EvidencePurpose.MonitorPerformance)
        {
            throw new UnauthorizedAccessException("Metric discovery requires an existing metrics grant.");
        }
        var items = new List<QuestionMetricOption>(MaximumItems);
        string? after = null;
        while (items.Count < MaximumItems)
        {
            var page = await query.ReadNativeCatalogAsync(grant, after, 11, token);
            foreach (var row in page.Take(10))
            {
                items.Add(new(row.KpiId, row.Label, row.Unit));
            }
            if (page.Count <= 10)
            {
                return new(items.ToArray(), false);
            }
            after = page[9].KpiId;
        }
        return new(items.ToArray(), true);
    }
}
