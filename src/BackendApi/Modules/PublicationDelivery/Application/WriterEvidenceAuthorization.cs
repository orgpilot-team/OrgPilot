using System.Text.Json;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record WriterEvidenceAuthorizationResult(IReadOnlyList<AcceptedWriterInsight> Insights,
    IReadOnlyList<AuthorizedReportMetric> AdditionalNumbers);

internal sealed class WriterEvidenceAuthorization(ReportEvidenceService evidence)
{
    internal async Task<WriterEvidenceAuthorizationResult> VerifyAsync(TrustedAgentJobContext context,
        ReportEvidenceRead read, IReadOnlyList<AcceptedWriterInsight> insights, AgentJobFence? fence,
        CancellationToken cancellationToken)
    {
        if (read is not { Evidence: { } proven, Canonical: { } canonical })
        {
            return new([], []);
        }

        var retained = new List<AcceptedWriterInsight>();
        var evidenceRows = ReportMetricProjection.Build(read).ToDictionary(row => row.Id, StringComparer.Ordinal);
        var supplementary = new Dictionary<string, AuthorizedReportMetric>(StringComparer.Ordinal);
        var reads = new Dictionary<(string Scope, string Measure, DateOnly Date, string? Dimension, string? Member),
            IReadOnlyList<VerifiedMetricEvidence>>();
        foreach (var insight in insights)
        {
            var rechecked = new List<AuthorizedReportMetric>();
            if (insight.MetricProofs is not { ValueKind: JsonValueKind.Array } proofs)
            {
                continue;
            }

            foreach (var record in proofs.EnumerateArray())
            {
                if (await VerifyRecordAsync(record) is not { } row)
                {
                    break;
                }

                rechecked.Add(row);
            }

            if (rechecked.Count != proofs.GetArrayLength())
            {
                continue;
            }

            retained.Add(insight);
            foreach (var row in rechecked.Where(row => !evidenceRows.ContainsKey(row.Id)))
            {
                supplementary.TryAdd(row.Id, row);
            }
        }

        return new(retained, supplementary.Values.OrderBy(row => row.Id, StringComparer.Ordinal).ToArray());

        async Task<AuthorizedReportMetric?> VerifyRecordAsync(JsonElement proof)
        {
            var scopeId = Text(proof, "entity_id")!;
            var id = Text(proof, "id")!;
            var period = proof.GetProperty("period_start").Deserialize<DateOnly>();
            var payload = proof.GetProperty("payload");
            var kpiId = Text(payload, "kpi_id")!;
            var dimensionType = Text(payload, "dimension_type");
            var dimensionValue = Text(payload, "dimension_value");
            if (!canonical.VisibleScopeIds.Contains(scopeId) || period > canonical.Report.Cutoff ||
                period != proof.GetProperty("period_end").Deserialize<DateOnly>())
            {
                return null;
            }

            if (evidenceRows.TryGetValue(id, out var original))
            {
                return Matches(original, proof) ? original : null;
            }

            var key = (scopeId, kpiId, period, dimensionType, dimensionValue);
            if (!reads.TryGetValue(key, out var authorized))
            {
                var selection = new RegisteredMetricSelection(scopeId, [kpiId], period, period, dimensionType,
                    dimensionValue, RegisteredMetricSelection.MaximumRecords);
                var result = await evidence.ReadRegisteredMetricsForActorAsync(new(context.ActorId), proven.Snapshot,
                    selection, fence, cancellationToken);
                authorized = result.Outcome == "available" && !result.Truncated ? result.Rows : [];
                reads.Add(key, authorized);
            }

            return authorized.Select(entry => entry.Metric).SingleOrDefault(candidate => Matches(candidate, proof));
        }
    }

    internal static bool Matches(AuthorizedReportMetric row, JsonElement proof)
    {
        var payload = proof.GetProperty("payload");
        return row.Id == Text(proof, "id") && row.ScopeId == Text(proof, "entity_id") &&
            row.Period == proof.GetProperty("period_start").Deserialize<DateOnly>() &&
            row.KpiId == Text(payload, "kpi_id") && row.QueryId == Text(payload, "query_id") &&
            row.DimensionType == Text(payload, "dimension_type") && row.DimensionValue == Text(payload, "dimension_value") &&
            row.DefinitionId == Text(payload, "definition_id") && row.Unit == Text(payload, "unit") &&
            row.Precision == payload.GetProperty("precision").Deserialize<int?>() &&
            JsonElement.DeepEquals(payload.GetProperty("value"), JsonSerializer.SerializeToElement(row.Value));
    }

    private static string? Text(JsonElement fixture, string property) => fixture.GetProperty(property).GetString();
}
