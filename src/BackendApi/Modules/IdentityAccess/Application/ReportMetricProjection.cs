using System.Security.Cryptography;
using System.Text.Json;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record AuthorizedReportMetric(string Id, string ScopeId, string KpiId, DateOnly Period,
    string? DimensionType, string? DimensionValue, decimal Value, string QueryId, string DefinitionId,
    string Unit, int? Precision, string Label);

internal static class ReportMetricProjection
{
    // Never use canonical JSON alone as authority. Only numbers independently matched to
    // scoped query rows by ReportEvidenceService are candidates for the model projection.
    internal static IReadOnlyList<AuthorizedReportMetric> Build(ReportEvidenceRead read)
    {
        if (read.Evidence is not { } proven || read.Canonical is not { } source
            || read.Outcome != "available"
            || source.Report.Candidate.GetProperty("Id").GetString() != proven.ReportId
            || source.Report.Evidence.GetProperty("Id").GetString() != proven.EvidenceId
            || source.Report.Evidence.GetProperty("SnapshotId").GetString() != proven.Snapshot.Id)
        {
            return [];
        }

        var raw = source.Report.Candidate.GetProperty("Numbers").EnumerateArray().ToArray();
        var result = new Dictionary<string, AuthorizedReportMetric>(StringComparer.Ordinal);
        foreach (var number in proven.Numbers)
        {
            if (!source.VisibleScopeIds.Contains(number.ScopeId) || number.Period != source.Report.Cutoff)
            {
                continue;
            }

            var matches = raw.Where(row => row.GetProperty("KpiId").GetString() == number.Measure
                && row.GetProperty("QueryId").GetString() == number.SourceQueryId
                && row.GetProperty("Dimension").GetString() == number.DimensionValue
                && row.GetProperty("Status").GetString() == "available"
                && row.GetProperty("Value").TryGetDecimal(out var value) && value == number.Value).ToArray();
            if (matches.Length != 1)
            {
                continue;
            }

            var metadata = matches[0];
            if (!TryText(metadata, "DefinitionId", out var definition)
                || !TryText(metadata, "Unit", out var unit) || !TryText(metadata, "Name", out var name))
            {
                continue;
            }

            int? precision = null;
            if (metadata.TryGetProperty("Precision", out var digits) && digits.ValueKind != JsonValueKind.Null)
            {
                if (!digits.TryGetInt32(out var count) || count < 0)
                {
                    continue;
                }

                precision = count;
            }

            // Stable per source/scope/period/dimension. Independent-witness checks
            // still use actual query/source identity, not this presentation ID.
            var id = StableId(proven.Snapshot, number);
            result.TryAdd(id, new(id, number.ScopeId, number.Measure, number.Period, number.DimensionType,
                number.DimensionValue, number.Value, number.SourceQueryId, definition, unit, precision, name));
        }

        return result.Values.OrderBy(metric => metric.Id, StringComparer.Ordinal).ToArray();
    }

    internal static string StableId(EvidenceSnapshot snapshot, ReportEvidenceNumber number) =>
        "metric-" + Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            snapshot.Id, number.ScopeId, number.Measure, number.Period,
            number.DimensionType, number.DimensionValue, number.SourceQueryId
        })));

    private static bool TryText(JsonElement row, string property, out string value)
    {
        value = row.TryGetProperty(property, out var item) && item.ValueKind == JsonValueKind.String
            ? item.GetString()! : "";
        return !string.IsNullOrWhiteSpace(value);
    }
}
