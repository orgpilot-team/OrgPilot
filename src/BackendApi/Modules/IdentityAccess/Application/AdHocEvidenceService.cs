using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal interface IAdHocEvidenceQueryPort : IScopedQueryPort
{
    Task<IReadOnlyList<JsonElement>> ReadAdHocAsync(EvidenceGrant grant, AdHocEvidenceQuery statement,
        CancellationToken cancellationToken, bool explainLimits = false);
    Task<IReadOnlyList<JsonElement>> ReadMetricPeriodEndpointsAsync(EvidenceGrant grant, AdHocEvidenceQuery statement,
        CancellationToken cancellationToken);
    Task<DateOnly?> ReadCutoffAsync(string snapshotId, CancellationToken cancellationToken);
    Task<IReadOnlyList<DashboardCatalogEntry>> ReadDashboardCatalogAsync(EvidenceGrant grant, CancellationToken token);
    Task<bool> VerifyQuestionChartRowsAsync(EvidenceGrant grant, string sourceQueryId,
        IReadOnlyList<IReadOnlyDictionary<string, JsonElement>> rows, CancellationToken cancellationToken);
    Task<decimal?> ReadPopulationPeriodAsync(EvidenceGrant grant, RegisteredMetricSelection selection,
        string sourceQueryId, CancellationToken token);
}

internal sealed class AdHocEvidenceService(IManagerIdentityResolver identities, AccessPolicy policy,
    IAdHocEvidenceQueryPort query, AuditService auditService)
{
    internal async Task<EvidenceRead> ReadAsync(VerifiedLogin? login, EvidenceSnapshot snapshot,
        EvidenceRequest request, string questionId, string sql, CancellationToken cancellationToken) =>
        await ReadForActorAsync(await identities.ResolveAsync(login, cancellationToken), snapshot, request,
            questionId, sql, cancellationToken);

    internal async Task<EvidenceRead> ReadForActorAsync(AuthenticatedManager? actor, EvidenceSnapshot snapshot,
        EvidenceRequest request, string questionId, string sql, CancellationToken cancellationToken,
        AgentJobFence? fence = null, MetricQuestionReadMode mode = MetricQuestionReadMode.None,
        bool preserveChartRows = false)
    {
        using var audit = new Activity("evidence.ad-hoc-read").SetIdFormat(ActivityIdFormat.W3C).Start();
        var id = Guid.NewGuid();
        if (actor is null || snapshot.PolicyVersion != EvidenceProjectionVersion.Current)
        {
            return new(id, "refused_out_of_scope", []);
        }

        var projection = await query.ReadProjectionAsync(snapshot.Id, cancellationToken);
        if (projection is null)
        {
            return new(id, "data_unavailable", []);
        }

        if (projection.Snapshot != snapshot || policy.Authorize(actor, projection, request) is not { } grant)
        {
            return new(id, "refused_out_of_scope", []);
        }

        if (string.IsNullOrWhiteSpace(questionId) || questionId.Length > 200 || request.Measure is not null ||
            AdHocEvidenceQuery.Parse(sql, request.Resource) is not { } statement)
        {
            throw new InvalidDataException("The ad-hoc query does not match an approved read specification.");
        }

        MetricQuestionRead? metricQuestion = null;
        string? reason = null;
        IReadOnlyList<JsonElement> rows;
        if (mode != MetricQuestionReadMode.None && request.Resource == EvidenceResource.Metrics)
        {
            var period = MetricQuestionPeriod.FromQuery(statement);
            var cutoff = await query.ReadCutoffAsync(snapshot.Id, cancellationToken);
            var compareTarget = mode is MetricQuestionReadMode.Target or MetricQuestionReadMode.CalendarWeekTarget;
            var chartRowsUnavailable = false;
            try
            {
                if (compareTarget && (period is null ||
                    statement.Filters.Any(filter => filter.Column is "value" or "source_query_id")))
                {
                    rows = [];
                    reason = "target_period_unresolved";
                }
                else if (period is not null && period.From > cutoff)
                {
                    rows = [];
                }
                else
                {
                    try
                    {
                        rows = period is not null && (!preserveChartRows || compareTarget)
                            ? await query.ReadMetricPeriodEndpointsAsync(grant, statement, cancellationToken)
                            : await query.ReadAdHocAsync(grant, statement, cancellationToken, explainLimits: true);
                    }
                    catch (BoundedEvidenceReadException) when (period is not null && preserveChartRows && !compareTarget)
                    {
                        rows = await query.ReadMetricPeriodEndpointsAsync(grant, statement, cancellationToken);
                        chartRowsUnavailable = true;
                    }
                }
                chartRowsUnavailable |= preserveChartRows && compareTarget &&
                    rows.Any(row => row.GetProperty("observations").GetInt64() > 2);
            }
            catch (BoundedEvidenceReadException)
            {
                rows = [];
                reason = "metric_read_too_broad";
            }

            var comparableCount = 0;
            if (mode == MetricQuestionReadMode.Target &&
                period is { } interval && interval.Through <= cutoff && rows.Count > 0)
            {
                var catalog = await query.ReadDashboardCatalogAsync(grant, cancellationToken);
                (rows, comparableCount) = await CompareTargetsAsync(actor, projection, grant, rows, catalog,
                    interval, cancellationToken);
            }
            metricQuestion = new(period, cutoff, compareTarget, comparableCount, chartRowsUnavailable);
        }
        else
        {
            rows = await query.ReadAdHocAsync(grant, statement, cancellationToken);
        }

        var outcome = rows.Count == 0 ? "data_unavailable" : "available";
        var hash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(rows)));
        await query.RecordAsync(new(id, actor.Id, snapshot, request, outcome, hash, audit.TraceId.ToHexString(),
            questionId, sql, fence?.JobId, fence?.AttemptNumber), cancellationToken);
        await auditService.RecordAsync(new(AuditEventKind.EvidenceRead, actor.Id, snapshot.Id,
            snapshot.OrganizationVersion, snapshot.PolicyVersion, "ad-hoc", "monitor-performance", request.ScopeId,
            outcome, hash, null, questionId, sql, audit.TraceId.ToHexString(), null), cancellationToken);
        return new(id, outcome, rows) { MetricQuestion = metricQuestion, Reason = reason };
    }

    private async Task<(IReadOnlyList<JsonElement> Rows, int ComparableCount)> CompareTargetsAsync(
        AuthenticatedManager actor, EvidenceProjection projection, EvidenceGrant grant, IReadOnlyList<JsonElement> rows,
        IReadOnlyList<DashboardCatalogEntry> catalog, MetricQuestionPeriod period, CancellationToken cancellationToken)
    {
        var comparableCount = 0;
        // A registered rolling value represents the exact span ending on its observation date.
        // A Saturday-to-Friday calendar week remains a separate target contract.
        var days = period.Through.DayNumber - period.From.DayNumber + 1;
        var window = days switch
        {
            1 => "day",
            7 when period.From.DayOfWeek != DayOfWeek.Saturday => "rolling7",
            30 => "rolling30",
            _ => null
        };
        var calendarWeek = days == 7 && period.From.DayOfWeek == DayOfWeek.Saturday;
        var bySource = catalog.Where(definition =>
                (definition.Window == window || !calendarWeek &&
                    definition.Window == "month-to-date" && days is >= 2 and <= 31) &&
                definition.Direction is 1 or -1 && definition.Target is not null)
            .ToLookup(definition => definition.SourceQueryId, StringComparer.Ordinal);
        var compared = new List<JsonElement>(rows.Count);
        var through = period.Through.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var row in rows)
        {
            var source = row.GetProperty("source_query_id").GetString()!;
            var definitions = bySource[source];
            if (row.GetProperty("period").GetString() != through ||
                row.TryGetProperty("dimension_type", out var dimension) && dimension.ValueKind != JsonValueKind.Null ||
                row.GetProperty("observations").GetInt64() != days ||
                definitions.Count() != 1 || definitions.Single() is not { } definition ||
                definition.KpiId != row.GetProperty("measure").GetString() ||
                !row.GetProperty("value").TryGetDecimal(out var actual) ||
                !decimal.TryParse(definition.Target, NumberStyles.Number, CultureInfo.InvariantCulture, out var target) ||
                policy.Authorize(actor, projection, grant.Request with { Measure = definition.KpiId }) is not { } measureGrant)
            {
                compared.Add(row);
                continue;
            }

            var projected = row.EnumerateObject().ToDictionary(property => property.Name, property => property.Value);
            if (!await query.VerifyQuestionChartRowsAsync(measureGrant, source, [projected], cancellationToken))
            {
                compared.Add(row);
                continue;
            }

            if (definition.Window == "month-to-date")
            {
                // This prior calculation carries the archived calendar and full coverage for this exact interval.
                var selection = new RegisteredMetricSelection(grant.Request.ScopeId, [definition.KpiId],
                    period.From, period.Through, null, null, days) { DashboardRead = true };
                if (await query.ReadPopulationPeriodAsync(measureGrant, selection, source, cancellationToken) != actual)
                {
                    compared.Add(row);
                    continue;
                }
            }

            projected.Add("label", JsonSerializer.SerializeToElement(definition.Label));
            projected.Add("target", JsonSerializer.SerializeToElement(target));
            projected.Add("target_shortfall", JsonSerializer.SerializeToElement((target - actual) * definition.Direction));
            compared.Add(JsonSerializer.SerializeToElement(projected));
            comparableCount++;
        }

        return (compared, comparableCount);
    }
}
