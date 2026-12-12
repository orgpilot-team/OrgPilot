using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.ChartPresentation.Contracts;
using OrgPilot.ChartPresentation.Serialization;
using OrgPilot.ChartPresentation.Validation;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record ReportVersionPage(string SnapshotId, string ScopeId,
    IReadOnlyList<ScopedPublishedReportVersion> Items, string? NextBeforeVersionRef);

internal sealed record ReportVersionView(ScopedPublishedReportVersion Version,
    PresentationResponse<JsonElement> Presentation);

internal sealed record PublishedProposalSource(string BlockId, string OptionId, string Receipt)
{
    internal string SourceRef => ReportDecisionProposal.BuildSourceRef(BlockId, OptionId);
}

internal sealed class ReportPresentationService(IPublishedReportReadPort query, ReportEvidenceService evidence,
    AccessPolicy access, SubmissionSchemas schemas, ChartPolicy defaultChartPolicy, IConfiguration configuration)
{
    private sealed record AuthorizedVersion(ScopedPublishedReportVersion Version, StoredPublishedReport Stored,
        EvidenceSnapshot Snapshot, JsonElement Content);

    internal async Task<ReportVersionPage?> ReadVersionsAsync(DecisionActor actor, EvidenceProjection current,
        int? requestedLimit, string? beforeVersionRef, CancellationToken token)
    {
        if (CurrentGrant(actor, current) is not { } grant)
        {
            return null;
        }
        var maximum = configuration.GetValue("ProductApi:MaximumPageSize", 100);
        if (maximum is < 1 or > 500)
        {
            throw new InvalidDataException("Product API page size configuration is invalid.");
        }
        var limit = requestedLimit ?? Math.Min(20, maximum);
        if (limit < 1 || limit > maximum || beforeVersionRef is not null && !ValidVersionRef(beforeVersionRef))
        {
            throw new ArgumentException("Invalid report page request.");
        }
        if (beforeVersionRef is not null &&
            (await query.ReadPublishedReportVersionsAsync(grant, beforeVersionRef, null, 1, token)).Count != 1)
        {
            throw new ArgumentException("Invalid report page cursor.");
        }

        var rows = await query.ReadPublishedReportVersionsAsync(grant, null, beforeVersionRef, limit + 1, token);
        var page = rows.Take(limit).ToArray();
        return new(current.Snapshot.Id, actor.ScopeId, page, rows.Count > limit ? page[^1].VersionRef : null);
    }

    internal async Task<ReportVersionView?> ReadVersionAsync(DecisionActor actor, EvidenceProjection current,
        string versionRef, CancellationToken token)
    {
        if (await ReadAuthorizedVersionAsync(actor, current, versionRef, token) is not { } authorized)
        {
            return null;
        }

        var version = authorized.Version;
        // Use only the accepted immutable publication projection. Rechecking the pinned
        // Worker evidence can withhold a chart; it can never reconstruct or replace it.
        var source = new ChartSource("report", version.ReportId, version.VersionRef, actor.ScopeId, version.SnapshotId);
        var bundle = await ReadChartsAsync(actor, authorized.Snapshot, source, authorized.Stored, authorized.Content, token);
        return new(version, Presentation(source, authorized.Content, bundle));
    }

    internal async Task<(string VersionRef, PublishedProposalSource[] Sources)?> ReadProposalSourcesAsync(
        DecisionActor actor, EvidenceProjection current, string reportId, EvidenceSnapshot snapshot,
        CancellationToken token)
    {
        var authorized = await ReadAuthorizedVersionAsync(actor, current, "report-version/" + reportId, token);
        if (authorized is null || authorized.Version.ReportId != reportId || authorized.Snapshot != snapshot ||
            authorized.Stored.ProposalSourcesJson is not { } json)
        {
            return null;
        }

        return (authorized.Version.VersionRef, JsonSerializer.Deserialize<PublishedProposalSource[]>(json) ?? []);
    }

    private async Task<AuthorizedVersion?> ReadAuthorizedVersionAsync(DecisionActor actor, EvidenceProjection current,
        string versionRef, CancellationToken token)
    {
        if (!ValidVersionRef(versionRef) || CurrentGrant(actor, current) is not { } currentGrant)
        {
            return null;
        }
        var versions = await query.ReadPublishedReportVersionsAsync(currentGrant, versionRef, null, 1, token);
        if (versions is not [var version] ||
            await query.ReadProjectionAsync(version.SnapshotId, token) is not { } pinned ||
            pinned.Snapshot != new EvidenceSnapshot(version.SnapshotId, version.OrganizationVersion, version.PolicyVersion) ||
            version.ScopeId != actor.ScopeId || version.OrganizationVersion != actor.OrganizationVersion ||
            version.PolicyVersion != EvidenceProjectionVersion.Current ||
            access.AuthorizeReport(new(actor.Id), pinned, actor.ScopeId) is not { } historicalGrant ||
            await query.ReadPublishedReportAsync(historicalGrant, versionRef, token) is not { } stored ||
            !HashMatches(stored.PayloadJson, stored.ContentHash))
        {
            return null;
        }

        var content = JsonSerializer.Deserialize<JsonElement>(stored.PayloadJson);
        if (!schemas.IsValid("brief_schema.json", content) ||
            content.GetProperty("manager_id").GetString() != actor.Id ||
            content.GetProperty("report_day").GetInt32() != version.ReportDay)
        {
            return null;
        }
        var read = await evidence.ReadForActorAsync(new(actor.Id), pinned.Snapshot, actor.ScopeId,
            version.ReportId, null, token);
        if (read.Evidence is not { } proven || !FormalBriefNumbers.Matches(content, proven.Numbers))
        {
            return null;
        }

        return new(version, stored, pinned.Snapshot, content);
    }

    private async Task<ChartBundle> ReadChartsAsync(DecisionActor actor, EvidenceSnapshot snapshot,
        ChartSource source, StoredPublishedReport stored, JsonElement content, CancellationToken token)
    {
        ChartBundle Unavailable(ChartPolicy policy) =>
            new(policy, [], [new("report-charts", "chart_unavailable", "نمودارهای گزارش در دسترس نیستند.")]);
        if (stored.ChartBundleJson is not { } json || stored.ChartBundleHash is not { } hash || !HashMatches(json, hash))
        {
            return Unavailable(defaultChartPolicy);
        }

        try
        {
            var accepted = ChartSpecSerializer.DeserializeBundle(json);
            if (accepted.Policy is null)
            {
                return Unavailable(defaultChartPolicy);
            }
            accepted.Policy.Validate();
            if (accepted.Charts.IsDefault || accepted.UnavailableCharts.IsDefault ||
                accepted.Charts.Any(chart => chart is null) || accepted.UnavailableCharts.Any(chart => chart is null) ||
                accepted.Charts.Length + (long)accepted.UnavailableCharts.Length > accepted.Policy.MaxCharts ||
                accepted.Charts.Select(chart => chart.ChartId).Concat(accepted.UnavailableCharts.Select(chart => chart.ChartId))
                    .Distinct(StringComparer.Ordinal).Count() != accepted.Charts.Length + accepted.UnavailableCharts.Length)
            {
                return Unavailable(accepted.Policy);
            }

            var current = await evidence.ReadValidatedChartBundleForActorAsync(new(actor.Id), snapshot,
                source.ScopeRef, source.Id, token);
            var valid = ImmutableArray.CreateBuilder<ChartSpec>();
            var unavailable = accepted.UnavailableCharts.ToBuilder();
            foreach (var chart in accepted.Charts)
            {
                var single = new ChartBundle(accepted.Policy, [chart], []);
                if (ChartSpecValidator.ValidateResponse(Presentation(source, content, single), accepted.Policy) is null &&
                    current is not null && current.Policy == accepted.Policy &&
                    current.Charts.Any(candidate => candidate.ChartId == chart.ChartId &&
                        ChartSpecSerializer.Serialize(candidate).SequenceEqual(ChartSpecSerializer.Serialize(chart))))
                {
                    valid.Add(chart);
                }
                else
                {
                    unavailable.Add(new(chart.ChartId, "chart_unavailable", "نمودار در دسترس نیست."));
                }
            }

            var result = new ChartBundle(accepted.Policy, valid.ToImmutable(), unavailable.ToImmutable());
            return ChartSpecValidator.ValidateResponse(Presentation(source, content, result), accepted.Policy) is null
                ? result : Unavailable(accepted.Policy);
        }
        catch (Exception ex) when (!token.IsCancellationRequested &&
            ex is NpgsqlException or TimeoutException or JsonException or ArgumentOutOfRangeException or InvalidDataException)
        {
            return Unavailable(defaultChartPolicy);
        }
    }

    private EvidenceGrant? CurrentGrant(DecisionActor actor, EvidenceProjection current) =>
        current.Snapshot.OrganizationVersion == actor.OrganizationVersion &&
        current.Snapshot.PolicyVersion == EvidenceProjectionVersion.Current
            ? access.AuthorizeReport(new(actor.Id), current, actor.ScopeId) : null;

    private static bool ValidVersionRef(string? value) =>
        value is { Length: > 15 and <= 420 } && value.StartsWith("report-version/", StringComparison.Ordinal) &&
        !value.Any(char.IsControl);

    private static bool HashMatches(string content, string hash) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content))) == hash;

    private static PresentationResponse<JsonElement> Presentation(ChartSource source, JsonElement content, ChartBundle bundle) =>
        new(ChartSpecValidator.SchemaVersion, source.Kind, source.Id, source.Version, source.ScopeRef,
            source.SnapshotId, "available", content, bundle.Charts, bundle.UnavailableCharts);
}
