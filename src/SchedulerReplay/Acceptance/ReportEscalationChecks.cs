using System.Text.Json;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.PublicationDelivery;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.Acceptance;

internal static class ReportEscalationChecks
{
    private const string ResultId = "daily-result";
    private const int ReportDay = 22;
    private static readonly DateOnly Cutoff = new(2026, 9, 4);
    private static readonly EvidenceSnapshot Snapshot = new("snapshot", "organization-version", EvidenceProjectionVersion.Current);
    private static readonly OrganizationRevision Organization = new(
        [new("ORG", null, "senior"), new("unit-operations", "ORG", "unit-lead"), new("unit-other", "ORG", "other-lead")],
        [new("team-owned", "unit-operations", "supervisor"), new("team-restricted", "unit-other", "restricted-supervisor")],
        [new("senior", "ORG"), new("unit-lead", "unit-operations"), new("other-lead", "unit-other"),
            new("supervisor", "team-owned"), new("restricted-supervisor", "team-restricted")], []);

    internal static async Task RunAsync(string dataDirectory)
    {
        var aggregate = new Signal("aggregate-episode", "unit-operations", "unit-lead", "aggregate-kpi", "aggregate-query", 14.5m);
        var scopedTeam = new Signal("own-episode", "team-owned", "supervisor", "own-kpi", "own-query", 27.25m);
        var restricted = new Signal("routed-episode", "team-restricted", "restricted-supervisor", "private-kpi", "private-query", 938.125m);
        var summaryOnly = restricted with { Episode = "summary-episode" };
        var wrongRecipient = restricted with { Episode = "wrong-recipient-episode" };
        var unbound = restricted with { Episode = "unbound-episode" };
        var items = new[]
        {
            new Item("canonical-group", "escalated", [restricted.Episode, aggregate.Episode]),
            new Item("summary-item", "escalated", [summaryOnly.Episode]),
            new Item("wrong-recipient-item", "escalated", [wrongRecipient.Episode]),
            new Item("unbound-item", "escalated", [unbound.Episode])
        };
        var senior = Report("senior", "ORG", "organization", items, [aggregate, restricted, summaryOnly, wrongRecipient, unbound],
            [(restricted.Episode, "senior"), (summaryOnly.Episode, "senior"), (wrongRecipient.Episode, "other-lead")]);
        var unit = Report("unit-lead", "unit-operations", "unit",
            [new("own-unit-item", "escalated", [scopedTeam.Episode]), new("foreign-item", "escalated", [restricted.Episode])],
            [scopedTeam, restricted], [(scopedTeam.Episode, "unit-lead"), (restricted.Episode, "unit-lead")]);
        var team = Report("supervisor", "team-owned", "team",
            [new("own-team-item", "new", [scopedTeam.Episode]), new("foreign-item", "escalated", [restricted.Episode])],
            [scopedTeam, restricted], [(restricted.Episode, "supervisor")]);
        var gateway = new EvidencePort([senior, unit, team], [aggregate, scopedTeam, restricted]);
        var evidence = new ReportEvidenceService(new ManagerIdentityResolver([]), new AccessPolicy(), gateway,
            new AuditService(new AuditPort()));

        var seniorRead = await ReadAsync(senior);
        var writer = Job(senior, seniorRead);
        Check(ReportWriterProjection.Build(writer, seniorRead, []) is { } result &&
            ItemIds(result).SequenceEqual(["canonical-group", "summary-item"]),
            "The senior report retains the mixed canonical group and the explicitly routed summary in canonical order");
        var seniorProjection = ReportWriterProjection.Build(writer, seniorRead, [])!;
        var input = JsonSerializer.Deserialize<JsonElement>(seniorProjection.InputJson);
        var group = input.GetProperty("report_context").GetProperty("items")[0];
        var summary = input.GetProperty("report_context").GetProperty("items")[1];
        Check(group.GetProperty("status").GetString() == "escalated" &&
            group.GetProperty("kpi_id").GetString() == aggregate.Kpi &&
            group.GetProperty("entity_id").GetString() == aggregate.Scope &&
            group.GetProperty("episode_refs").EnumerateArray().Select(row => row.GetString())
                .SequenceEqual([restricted.Episode, aggregate.Episode]) &&
            group.GetProperty("escalation_refs")[0].GetString() == EscalationRef(restricted.Episode, "senior") &&
            group.GetProperty("value_ref").GetString() == seniorProjection.Metrics.Single().Id,
            "The group retains recipient routing and its independently authorized unit metric");
        Check(summary.GetProperty("entity_id").GetString() == "ORG" && summary.GetProperty("kpi_id").ValueKind == JsonValueKind.Null &&
            summary.GetProperty("dimension").ValueKind == JsonValueKind.Null &&
            summary.GetProperty("owner_manager_id").ValueKind == JsonValueKind.Null &&
            summary.GetProperty("value_ref").ValueKind == JsonValueKind.Null &&
            summary.GetProperty("escalation_refs")[0].GetString() == EscalationRef(summaryOnly.Episode, "senior") &&
            !DisclosesRestrictedDetails(seniorProjection.InputJson, restricted),
            "A routed summary supplies opaque routing and no team measurement, owner, name, dimension, or query");

        var analysis = AnalysisJob(writer, aggregate.Episode);
        var definition = new ScopedReportDefinition("definition-" + aggregate.Kpi, aggregate.Kpi, aggregate.Scope,
            aggregate.Kpi, "count", 1, "threshold", null, null, null, null, []);
        Check(ReportAnalysisProjection.Build(analysis, seniorRead, definition) is { } analysisInput &&
            !DisclosesRestrictedDetails(analysisInput.InputJson, restricted) &&
            ReportAnalysisProjection.Select(AnalysisJob(writer, restricted.Episode), seniorRead) is null,
            "The analyzer accepts the visible member of a mixed group and cannot anchor on the routed team member");

        await CheckOwnReportAsync(unit, scopedTeam, "own-unit-item", "escalated");
        await CheckOwnReportAsync(team, scopedTeam, "own-team-item", "new");
        Check((await evidence.ReadForActorAsync(new("unit-lead"), Snapshot, unit.Scope, senior.Id, null, default, true)).Canonical is null &&
            (await evidence.ReadForActorAsync(new("supervisor"), Snapshot, team.Scope, unit.Id, null, default, true)).Canonical is null &&
            (await evidence.ReadForActorAsync(new("senior"), Snapshot, restricted.Scope, senior.Id, null, default, true)).Canonical is null,
            "Senior, unit and team recipient grants reject unowned report scopes or report identities");

        var store = new PublicationPort();
        var publisher = new ReportPublisher(store, new SubmissionSchemas(dataDirectory), evidence);
        var rendered = FormalReportRenderer.Render(seniorProjection, null);
        var scheduled = new ScheduledReport(senior.Id, senior.Actor, senior.Scope, Snapshot, "config", ReportDay,
            DateTime.UtcNow.AddMinutes(1), false, 1);
        var published = await publisher.PublishAsync("fixture-run", scheduled, rendered.Payload, "trace",
            seniorProjection.Evidence.Numbers, default, selectedOptions: rendered.SelectedOptions);
        var content = JsonSerializer.Deserialize<JsonElement>(published.Payload);
        var publishedItems = content.GetProperty("items");
        Check(store.Version == published && content.GetProperty("manager_id").GetString() == senior.Actor &&
            publishedItems[0].GetProperty("item_id").GetString() == "canonical-group" &&
            publishedItems[0].GetProperty("value").GetDecimal() == aggregate.Value &&
            publishedItems[1].GetProperty("value").ValueKind == JsonValueKind.Null &&
            publishedItems.EnumerateArray().All(item => item.GetProperty("causes").GetArrayLength() == 0) &&
            FormalBriefNumbers.Matches(content, seniorRead.Evidence!.Numbers) &&
            !DisclosesRestrictedDetails(published.Payload, restricted),
            "The formal publisher accepts the mixed group and exact authorized value without inventing a team number or cause");
        Console.WriteLine("PASS Senior, unit, and team report escalation access and mixed-group formal publication");

        Task<ReportEvidenceRead> ReadAsync(Fixture report) =>
            evidence.ReadForActorAsync(new(report.Actor), Snapshot, report.Scope, report.Id, null, default, true);

        async Task CheckOwnReportAsync(Fixture fixture, Signal allowed, string itemId, string status)
        {
            var read = await ReadAsync(fixture);
            var job = Job(fixture, read);
            var projection = ReportWriterProjection.Build(job, read, []);
            Check(projection is not null && ItemIds(projection).SequenceEqual([itemId]) &&
                projection.Evidence.Numbers is [{ ScopeId: var scope, Value: var value }] &&
                scope == allowed.Scope && value == allowed.Value, $"{fixture.Actor} receives only the authorized team report data");
            Check(projection!.InputJson.Contains($"\"status\":\"{status}\"", StringComparison.Ordinal) &&
                !DisclosesRestrictedDetails(projection.InputJson, restricted) &&
                ReportAnalysisProjection.Select(AnalysisJob(job, allowed.Episode), read) is not null &&
                ReportAnalysisProjection.Select(AnalysisJob(job, restricted.Episode), read) is null,
                $"{fixture.Actor} keeps the correct lifecycle and may analyze only its own authorized signal");
        }
    }

    private static bool DisclosesRestrictedDetails(string json, Signal restricted) =>
        new[] { restricted.Kpi, restricted.Scope, restricted.Query, restricted.Owner, "938.125", "private-dimension" }
            .Any(value => json.Contains(value, StringComparison.Ordinal));

    private static IEnumerable<string?> ItemIds(PreparedWriterInput projection) =>
        JsonSerializer.Deserialize<JsonElement>(projection.InputJson).GetProperty("report_context").GetProperty("items")
            .EnumerateArray().Select(item => item.GetProperty("item_id").GetString());

    private static LeasedAgentContext Job(Fixture fixture, ReportEvidenceRead read) => new(
        "writer", "WriteManagerReport", "input", new(fixture.Actor, "report-package", "monitor-performance", fixture.Scope,
            ReportAnalysisProjection.ScopeFingerprint(Snapshot, fixture.Scope, read.Canonical!.VisibleScopeIds),
            Snapshot.Id, Snapshot.OrganizationVersion, Snapshot.PolicyVersion, "config", "1.0", "report-v1", [fixture.Id], fixture.Id), "trace");

    private static LeasedAgentContext AnalysisJob(LeasedAgentContext writer, string episode) =>
        writer with { JobType = "AnalyzeSignal", Context = writer.Context with { SubjectRef = episode } };

    private static string EscalationRef(string episode, string actor) => $"{ResultId}/{episode}/{actor}/escalation";

    private static Fixture Report(string actor, string scope, string level, Item[] items, Signal[] signals,
        (string Episode, string Actor)[] escalations)
    {
        var id = "report-" + actor;
        var evidenceId = "evidence-" + actor;
        var reportScope = new { ManagerId = actor, EntityId = scope, Snapshot.OrganizationVersion };
        var numbers = signals.DistinctBy(signal => signal.Query).Select(signal => new
        {
            KpiId = signal.Kpi, Name = signal.Kpi, QueryId = signal.Query, DefinitionId = "definition-" + signal.Kpi,
            Unit = "count", Dimension = (string?)null, signal.Value, Status = "available"
        }).ToArray();
        var candidate = JsonSerializer.SerializeToElement(new
        {
            Id = id, Scope = reportScope, Items = items, OpenItems = Array.Empty<Item>(),
            DataIssues = Array.Empty<object>(), Numbers = numbers
        });
        var evidence = JsonSerializer.SerializeToElement(new
        {
            Id = evidenceId, SnapshotId = Snapshot.Id, Scope = reportScope, Versions = new { Configuration = "config" },
            FollowUps = Array.Empty<object>(),
            RecipientContext = new
            {
                ManagementLevel = level, PriorityKpiIds = Array.Empty<string>(),
                Signals = signals.Select(signal => new
                {
                    EpisodeId = signal.Episode, OpenedDay = 2, NarrativeEligible = true,
                    EscalationRef = escalations.Where(row => row.Episode == signal.Episode)
                        .Select(row => EscalationRef(row.Episode, row.Actor)).SingleOrDefault()
                })
            },
            Signals = signals.Select(signal => new
            {
                EpisodeId = signal.Episode,
                Condition = new
                {
                    KpiId = signal.Kpi, ScopeId = signal.Scope, OwnerId = signal.Owner,
                    Dimension = signal.Kpi == "private-kpi" ? "private-dimension" : null,
                    signal.Value, Kind = "threshold", Severity = 2, Direction = 1, Deviation = 1m,
                    Evidence = new { QueryId = signal.Query, ObservedOn = Cutoff }
                }
            })
        });
        return new(id, actor, scope, new(ResultId, ReportDay, Cutoff, candidate, evidence),
            new(evidenceId, Cutoff, signals.Select(signal => signal.Query).ToHashSet(StringComparer.Ordinal),
                candidate.GetProperty("Numbers")));
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException("Report escalation check failed: " + message);
    }

    private sealed record Signal(string Episode, string Scope, string Owner, string Kpi, string Query, decimal Value);
    private sealed record Item(string Id, string Status, string[] EpisodeIds);
    private sealed record Fixture(string Id, string Actor, string Scope, StoredCanonicalReport Canonical, StoredReportEvidence Evidence);

    private sealed class EvidencePort(Fixture[] reports, Signal[] signals) : IReportEvidencePort
    {
        private Fixture? ForGrant(EvidenceGrant grant, string reportId) => reports.SingleOrDefault(report =>
            report.Id == reportId && grant.Snapshot == Snapshot && grant.Request.ScopeId == report.Scope &&
            grant.ManagerId == report.Actor && grant.Request.Resource == EvidenceResource.ReportPackage);

        public Task<EvidenceProjection?> ReadProjectionAsync(string snapshotId, CancellationToken cancellationToken) =>
            Task.FromResult<EvidenceProjection?>(snapshotId == Snapshot.Id ? new(Snapshot, Organization) : null);

        public Task<IReadOnlyList<JsonElement>> ReadAsync(EvidenceGrant grant, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JsonElement>>(signals.Where(signal => grant.Request is
                { Resource: EvidenceResource.Metrics, ScopeId: var scope } && signal.Scope == scope)
                .Select(signal => JsonSerializer.SerializeToElement(new
                {
                    scope_id = signal.Scope, period = Cutoff, measure = signal.Kpi, source_query_id = signal.Query, value = signal.Value
                })).ToArray());

        public Task<StoredReportEvidence?> ReadReportAsync(EvidenceGrant grant, string reportId, CancellationToken cancellationToken) =>
            Task.FromResult(ForGrant(grant, reportId)?.Evidence);

        public Task<StoredCanonicalReport?> ReadCanonicalAsync(EvidenceGrant grant, string reportId, CancellationToken cancellationToken) =>
            Task.FromResult(ForGrant(grant, reportId)?.Canonical);

        public Task RecordAsync(EvidenceReadReceipt receipt, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<StoredReportChartBundle?> ReadChartBundleAsync(EvidenceGrant grant, string reportId, CancellationToken cancellationToken) =>
            Task.FromResult<StoredReportChartBundle?>(null);
        public Task<bool> VerifyChartPointsAsync(EvidenceGrant grant, string queryId,
            OrgPilot.ChartPresentation.Contracts.ChartSpec chart, DateOnly from, DateOnly through, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No chart was requested by this fixture.");
        public Task<ScopedReportDefinition?> ReadReportDefinitionAsync(EvidenceGrant grant, string queryId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No report definition was requested by this fixture.");
        public Task<bool> HasReportQueryCheckAsync(EvidenceGrant grant, string queryId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No query replay was requested by this fixture.");
        public Task<IReadOnlyList<VerifiedMetricEvidence>> ReadVerifiedMetricHistoryAsync(EvidenceGrant grant,
            RegisteredMetricSelection selection, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No metric history was requested by this fixture.");
        public Task<IReadOnlyList<JsonElement>> ReadReportDrillsAsync(EvidenceGrant grant, DateOnly cutoff, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JsonElement>>([]);
        public Task<IReadOnlyList<ReportWorkflowReference>> ReadWorkflowReferencesAsync(EvidenceGrant grant, string reportId,
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ReportWorkflowReference>>([]);
    }

    private sealed class AuditPort : IAuditStore
    {
        public Task AppendAsync(AuditEvent auditEvent, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class PublicationPort : IReportPublicationStore
    {
        internal PublishedReportVersion? Version { get; private set; }

        public Task<PublishedReportVersion?> ReadAsync(string runId, string reportId, CancellationToken token) =>
            Task.FromResult(Version);

        public Task<PublishedReportVersion?> ReadExistingRecoveryAsync(string runId, string reportId, CancellationToken token) =>
            Task.FromResult(Version);

        public Task<PublishedReportVersion> PublishAsync(string runId, string reportId, string payload, string traceId,
            FinalReportValidation validation, string? predecessorRef, string? chartJson, string? chartHash,
            string? selectedOptions, CancellationToken token, bool recovery = false)
        {
            Check(validation.ActorId == "senior" && validation.ScopeId == "ORG" &&
                validation.SnapshotId == Snapshot.Id && validation.OrganizationVersion == Snapshot.OrganizationVersion &&
                validation.PolicyVersion == Snapshot.PolicyVersion && validation.ConfigurationVersion == "config" &&
                validation.ReportDay == ReportDay && validation.EvidenceId == "evidence-senior" &&
                validation.ValidatorVersion == "formal-brief-v1", "Formal publication receives the pinned final validation.");
            Version = new("report-version/" + reportId, payload, AuditService.HashOf(payload), traceId);
            return Task.FromResult(Version);
        }
    }
}
