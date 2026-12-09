using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

// Discovery metadata only: no values, SQL, ownership or new scope grants.
// Labels are untrusted user-configured data, not model instructions.
internal sealed record QuestionMetricOption(string Measure, string Label, string Unit);
internal sealed record QuestionMetricCatalog(QuestionMetricOption[] Items, bool Truncated);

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
