using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record StoredReportEvidence(string EvidenceId, IReadOnlySet<string> QueryIds, JsonElement Numbers);

internal sealed record ReportEvidenceNumber(string ScopeId, string Measure, DateOnly Period, decimal Value,
    string SourceQueryId);

internal sealed record ScopedReportEvidence(string ReportId, string EvidenceId, EvidenceSnapshot Snapshot,
    IReadOnlyList<ReportEvidenceNumber> Numbers);

internal sealed record ReportEvidenceRead(Guid QueryId, string Outcome, ScopedReportEvidence? Evidence);

internal interface IReportEvidencePort : IScopedQueryPort
{
    Task<StoredReportEvidence?> ReadReportAsync(EvidenceGrant grant, string reportId, CancellationToken cancellationToken);
}

internal sealed class ReportEvidenceService(IManagerIdentityResolver identities, AccessPolicy policy, IReportEvidencePort query)
{
    internal async Task<ReportEvidenceRead> ReadAsync(VerifiedLogin? login, EvidenceSnapshot snapshot,
        string scopeId, string reportId, CancellationToken cancellationToken)
    {
        using var audit = new Activity("evidence.report-read").SetIdFormat(ActivityIdFormat.W3C).Start();
        var id = Guid.NewGuid();
        var actor = await identities.ResolveAsync(login, cancellationToken);
        if (actor is null || snapshot.PolicyVersion != EvidenceProjectionVersion.Current ||
            string.IsNullOrWhiteSpace(reportId) || reportId.Length > 200)
        {
            return new(id, "refused_out_of_scope", null);
        }

        var projection = await query.ReadProjectionAsync(snapshot.Id, cancellationToken);
        if (projection is null)
        {
            return new(id, "data_unavailable", null);
        }

        if (projection.Snapshot != snapshot || policy.AuthorizeReport(actor, projection, scopeId) is not { } grant ||
            policy.DescribeDashboardAccess(actor, projection) is not { } access)
        {
            return new(id, "refused_out_of_scope", null);
        }

        var stored = await query.ReadReportAsync(grant, reportId, cancellationToken);
        ScopedReportEvidence? evidence = null;
        if (stored is not null)
        {
            var reportNumbers = ReadCandidateNumbers(stored);
            var numbers = new List<ReportEvidenceNumber>();
            foreach (var scope in access.VisibleScopes)
            {
                var request = new EvidenceRequest(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, scope.Id);
                if (policy.Authorize(actor, projection, request) is { } metricGrant)
                {
                    var rows = await query.ReadAsync(metricGrant, cancellationToken);
                    AddProvenNumbers(rows, reportNumbers, scope.Id, numbers);
                }
            }

            evidence = new(reportId, stored.EvidenceId, snapshot, numbers);
        }

        // A missing and an inaccessible report share the same response, so callers cannot probe report identifiers.
        var outcome = evidence is null ? "refused_out_of_scope" : "available";
        var hash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(evidence)));
        await query.RecordAsync(new(id, actor.Id, snapshot, grant.Request, outcome, hash, audit.TraceId.ToHexString()),
            cancellationToken);
        return new(id, outcome, evidence);
    }

    private static HashSet<(string Measure, string QueryId, decimal Value)> ReadCandidateNumbers(StoredReportEvidence report)
    {
        HashSet<(string, string, decimal)> numbers = [];
        foreach (var number in report.Numbers.EnumerateArray())
        {
            if (number.GetProperty("Status").GetString() == "available" &&
                number.GetProperty("Dimension").ValueKind == JsonValueKind.Null &&
                number.GetProperty("Value").ValueKind == JsonValueKind.Number &&
                number.GetProperty("KpiId").GetString() is { } measure &&
                number.GetProperty("QueryId").GetString() is { } queryId && report.QueryIds.Contains(queryId))
            {
                numbers.Add((measure, queryId, number.GetProperty("Value").GetDecimal()));
            }
        }

        return numbers;
    }

    private static void AddProvenNumbers(IReadOnlyList<JsonElement> rows,
        HashSet<(string Measure, string QueryId, decimal Value)> reportNumbers, string scopeId,
        List<ReportEvidenceNumber> numbers)
    {
        foreach (var row in rows)
        {
            if (row.GetProperty("scope_id").GetString() == scopeId &&
                row.GetProperty("measure").GetString() is { } measure &&
                row.GetProperty("source_query_id").GetString() is { } queryId &&
                row.GetProperty("value").TryGetDecimal(out var value) && reportNumbers.Contains((measure, queryId, value)))
            {
                var period = row.GetProperty("period").Deserialize<DateOnly>();
                numbers.Add(new(scopeId, measure, period, value, queryId));
            }
        }
    }
}
