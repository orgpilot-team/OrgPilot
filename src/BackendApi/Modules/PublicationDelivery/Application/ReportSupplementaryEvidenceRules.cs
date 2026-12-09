using System.Text;
using System.Text.Json;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

// Shape and local coherence checks only. Selectors are not grants; the
// operation adapter must still authorize the complete pinned data request.
internal sealed record SupplementaryEvidenceSelector(string OperationId, JsonElement Parameters);

internal static class ReportSupplementaryEvidenceRules
{
    internal const int MaximumRequestBytes = 32768;
    internal const int DefaultMaximumRequests = 3;

    internal static SupplementaryEvidenceSelector? Parse(string requestJson, DateOnly cutoff)
    {
        if (Encoding.UTF8.GetByteCount(requestJson) > MaximumRequestBytes ||
            !ReportMessageSchema.IsValid("SupplementaryEvidenceRequest", requestJson))
        {
            return null;
        }

        using var request = JsonDocument.Parse(requestJson);
        var parameters = request.RootElement.GetProperty("parameters");
        if (parameters.TryGetProperty("period_start", out var from))
        {
            var start = from.Deserialize<DateOnly>();
            var end = parameters.GetProperty("period_end").Deserialize<DateOnly>();
            if (start > end || end > cutoff)
            {
                return null;
            }
        }

        return new(request.RootElement.GetProperty("operation_id").GetString()!, parameters.Clone());
    }

    internal static RegisteredMetricSelection? MetricSelection(SupplementaryEvidenceSelector selector)
    {
        if (selector.OperationId is not ("metric_history" or "metric_breakdown" or "related_metrics"))
        {
            return null;
        }

        var parameters = selector.Parameters;
        var measures = selector.OperationId == "related_metrics"
            ? parameters.GetProperty("kpi_ids").EnumerateArray().Select(item => item.GetString()!).ToArray()
            : [parameters.GetProperty("kpi_id").GetString()!];
        var requestedLimit = parameters.TryGetProperty("limit", out var limit)
            ? limit.GetInt32() : RegisteredMetricSelection.MaximumRecords;
        var selection = new RegisteredMetricSelection(parameters.GetProperty("entity_id").GetString()!,
            measures, parameters.GetProperty("period_start").Deserialize<DateOnly>(),
            parameters.GetProperty("period_end").Deserialize<DateOnly>(),
            parameters.TryGetProperty("dimension_type", out var type) ? type.GetString() : null,
            parameters.TryGetProperty("dimension_value", out var value) ? value.GetString() : null,
            Math.Min(requestedLimit, RegisteredMetricSelection.MaximumRecords));
        return selection.IsValid() ? selection : null;
    }

    // Every delivered ref must be either in the actually retained, reauthorized
    // context or in this response. New payloads must have unique, nonexisting IDs.
    // The calling use case is responsible for proving their authorization/provenance.
    internal static bool HasConsistentReferences(string resultJson, IReadOnlySet<string> retainedIds)
    {
        if (!ReportMessageSchema.IsValid("SupplementaryEvidenceResult", resultJson))
        {
            return false;
        }

        using var result = JsonDocument.Parse(resultJson);
        var root = result.RootElement;
        var refs = root.GetProperty("evidence_refs").EnumerateArray().Select(e => e.GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        var newIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in root.GetProperty("evidence").EnumerateArray())
        {
            var id = item.GetProperty("id").GetString()!;
            if (retainedIds.Contains(id) || !newIds.Add(id) || !refs.Contains(id))
            {
                return false;
            }
        }

        return refs.All(id => retainedIds.Contains(id) || newIds.Contains(id));
    }
}
