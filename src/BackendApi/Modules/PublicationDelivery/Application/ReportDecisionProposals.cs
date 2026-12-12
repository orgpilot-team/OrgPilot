using System.Globalization;
using System.Text.Json;
using Npgsql;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed class ReportDecisionProposals(NpgsqlDataSource source, ReportEvidenceService reportEvidence,
    IPublishedReportReadPort publications, ReportPresentationService presentation)
    : IReportDecisionProposals
{
    private sealed record AcceptedOptions(string BlockId, string ReportId, EvidenceSnapshot Snapshot,
        string ScopeFingerprint, string Receipt, JsonElement Options);

    public async Task<IReadOnlyList<ReportDecisionProposal>> ReadAsync(DecisionActor actor,
        CancellationToken cancellationToken, bool includePublication = false)
    {
        var accepted = await ReadAcceptedAsync(actor, cancellationToken);
        var current = includePublication && accepted.Count > 0
            ? await publications.ReadLatestProjectionAsync(cancellationToken) : null;
        var proposals = new List<ReportDecisionProposal>();
        foreach (var report in accepted.GroupBy(block => (block.ReportId, block.Snapshot)))
        {
            var read = await reportEvidence.ReadForActorAsync(new(actor.Id), report.Key.Snapshot, actor.ScopeId,
                report.Key.ReportId, null, cancellationToken, includeCanonical: true);
            if (read.Canonical is not { } canonical || read.Evidence is null)
            {
                continue;
            }

            var fingerprint = ReportAnalysisProjection.ScopeFingerprint(read.Evidence.Snapshot, actor.ScopeId,
                canonical.VisibleScopeIds);
            if (!canonical.Report.Evidence.GetProperty("Versions").TryGetProperty("KpiVersions", out var versions) ||
                versions.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            var definitions = versions.EnumerateArray().ToDictionary(version => Text(version, "KpiId")!,
                version => Text(version, "DefinitionId")!, StringComparer.Ordinal);
            var numbers = ReportMetricProjection.Build(read).ToDictionary(number => number.Id, StringComparer.Ordinal);
            var publication = current is null ? null : await presentation.ReadProposalSourcesAsync(actor, current,
                report.Key.ReportId, report.Key.Snapshot, cancellationToken);
            foreach (var block in report.Where(block => block.ScopeFingerprint == fingerprint))
            {
                proposals.AddRange(block.Options.EnumerateArray()
                    .Select(option => Project(option, block.BlockId, block.ReportId, block.Receipt,
                        actor.Today, canonical.VisibleScopeIds, numbers, definitions))
                    .OfType<ReportDecisionProposal>()
                    .Select(proposal => publication is { } version && version.Sources.Any(source =>
                        source.BlockId == block.BlockId && source.SourceRef == proposal.SourceRef &&
                        source.Receipt == proposal.ValidationReceiptRef)
                        ? proposal with { ReportVersionRef = version.VersionRef } : proposal));
            }
        }

        return proposals.DistinctBy(proposal => proposal.SourceRef, StringComparer.Ordinal).ToArray();
    }

    public async Task<DecisionSourceDetails> ReadDecisionSourceAsync(DecisionActor actor, Guid decisionId,
        string receipt, CancellationToken token)
    {
        var matches = await ReadAcceptedAsync(actor, token, receipt);
        if (matches is not [var block])
        {
            return DecisionSourceDetails.Empty("unavailable");
        }
        var read = await reportEvidence.ReadForActorAsync(new(actor.Id), block.Snapshot, actor.ScopeId,
            block.ReportId, null, token, includeCanonical: true);
        if (read.Canonical is not { } canonical || read.Evidence is null ||
            ReportAnalysisProjection.ScopeFingerprint(read.Evidence.Snapshot, actor.ScopeId,
                canonical.VisibleScopeIds) != block.ScopeFingerprint)
        {
            return DecisionSourceDetails.Empty("withheld");
        }
        var option = FindAdoptedOption(block.Options, block.BlockId, receipt, decisionId);
        if (option is not { } selected)
        {
            return DecisionSourceDetails.Empty("unavailable");
        }
        var optionId = Text(selected, "option_id")!;
        var sourceRef = ReportDecisionProposal.BuildSourceRef(block.BlockId, optionId);
        var current = await publications.ReadLatestProjectionAsync(token);
        var version = current is null ? null : await presentation.ReadProposalSourcesAsync(actor, current,
            block.ReportId, block.Snapshot, token);
        var numbers = ReportMetricProjection.Build(read).ToDictionary(number => number.Id, StringComparer.Ordinal);
        var expectedEffect = selected.GetProperty("expected_effect");
        return DecisionSourceDetails.Empty("available", "report") with
        {
            Reference = sourceRef,
            ReportId = block.ReportId,
            ReportVersionRef = version is { } published && published.Sources.Any(source =>
                source.BlockId == block.BlockId && source.SourceRef == sourceRef && source.Receipt == receipt)
                ? published.VersionRef : null,
            SelectedOptionId = optionId,
            Risk = Render(Text(selected, "risk_fa")),
            Cost = Render(Text(selected, "cost_fa")),
            ExpectedImpact = expectedEffect.ValueKind == JsonValueKind.Object
                ? Render(Text(expectedEffect, "text_fa")) : null,
            Confidence = selected.GetProperty("confidence").GetDecimal(),
            EvidenceRefs = EvidenceRefs(selected).Concat(EvidenceRefs(expectedEffect))
                .Distinct(StringComparer.Ordinal).ToArray()
        };

        string? Render(string? text) => text is not null && ReportLocalRules.ReferencedNumbers(text).All(numbers.ContainsKey)
            ? ReportLocalRules.RenderNumbers(text, key => numbers[key].Value.ToString(CultureInfo.InvariantCulture))
            : null;
    }

    internal static JsonElement? FindAdoptedOption(JsonElement options, string blockId, string receipt, Guid decisionId)
    {
        var selected = options.EnumerateArray().Where(option =>
            ReportDecisionProposal.AdoptionId(ReportDecisionProposal.BuildSourceRef(blockId, Text(option, "option_id")!),
                receipt) == decisionId).Take(2).ToArray();
        return selected is [var match] ? match : null;
    }

    private static IEnumerable<string> EvidenceRefs(JsonElement option) =>
        option.ValueKind == JsonValueKind.Object && option.TryGetProperty("evidence_ids", out var ids)
            ? ids.EnumerateArray().Select(id => id.GetString()!)
            : [];

    internal static ReportDecisionProposal? Project(JsonElement option, string blockId, string reportId, string receipt,
        DateOnly today, IReadOnlySet<string> visibleScopes, IReadOnlyDictionary<string, AuthorizedReportMetric> numbers,
        IReadOnlyDictionary<string, string> definitions)
    {
        if (Text(option, "proposed_owner_entity_id") is not { } owner || !visibleScopes.Contains(owner) ||
            Text(option, "deadline_proposal") is not { } deadlineText ||
            !DateOnly.TryParseExact(deadlineText, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var deadline) || deadline < today ||
            option.GetProperty("success_metric_proposal") is not { ValueKind: JsonValueKind.Object } success ||
            success.GetProperty("guardrails") is not { ValueKind: JsonValueKind.Array } guardrails ||
            guardrails.GetArrayLength() != 1)
        {
            return null;
        }

        var target = ReadMetric(success, "target_kpi_id", "target_entity_id", "target_value_ref", "proposed_target_value");
        var guardrail = ReadMetric(guardrails[0], "kpi_id", "entity_id", "limit_ref", "proposed_limit_value");
        var text = Text(option, "action_fa")!;
        if (target is null || guardrail is null || !ReportLocalRules.ReferencedNumbers(text).All(numbers.ContainsKey))
        {
            return null;
        }

        return new(ReportDecisionProposal.BuildSourceRef(blockId, Text(option, "option_id")!), reportId, receipt,
            ReportLocalRules.RenderNumbers(text, key => numbers[key].Value.ToString(CultureInfo.InvariantCulture)),
            new[] { owner, target.EntityId, guardrail.EntityId }.Distinct(StringComparer.Ordinal).ToArray(),
            deadline, new(target, success.GetProperty("measurement_window_days").GetInt32(), guardrail));

        DecisionMetricCriterion? ReadMetric(JsonElement metric, string idField, string scopeField, string referenceField,
            string explicitValue)
        {
            var kpiId = Text(metric, idField);
            var scope = Text(metric, scopeField);
            if (kpiId is null || scope is null || !visibleScopes.Contains(scope) ||
                !definitions.TryGetValue(kpiId, out var definitionId))
            {
                return null;
            }

            decimal value;
            if (Text(metric, referenceField) is { } reference)
            {
                if (!numbers.TryGetValue(reference, out var observed) || observed.KpiId != kpiId ||
                    observed.ScopeId != scope || observed.DimensionValue is not null || observed.DefinitionId != definitionId)
                {
                    return null;
                }

                value = observed.Value;
            }
            else if (!metric.TryGetProperty(explicitValue, out var supplied) || !supplied.TryGetDecimal(out value))
            {
                return null;
            }

            var comparison = Text(metric, "comparison") switch
            {
                "gt" => DecisionMetricComparison.GreaterThan,
                "gte" => DecisionMetricComparison.AtLeast,
                "lt" => DecisionMetricComparison.LessThan,
                "lte" => DecisionMetricComparison.AtMost,
                _ => (DecisionMetricComparison?)null
            };
            return comparison is { } rule ? new(kpiId, scope, value, rule, definitionId) : null;
        }
    }

    private async Task<IReadOnlyList<AcceptedOptions>> ReadAcceptedAsync(DecisionActor actor,
        CancellationToken cancellationToken, string? receipt = null)
    {
        await using var command = source.CreateCommand(receipt is null ? """
            SELECT block_id,report_id,snapshot_id,policy_version,scope_fingerprint,validation_receipt_ref,approved_options::text
            FROM report_analysis.read_decision_proposals(@manager,@scope,@organization)
            """ : """
            SELECT block_id,report_id,snapshot_id,policy_version,scope_fingerprint,validation_receipt_ref,approved_options::text
            FROM report_analysis.read_decision_proposal_source(@manager,@scope,@organization,@receipt)
            """);
        command.Parameters.AddWithValue("manager", actor.Id);
        command.Parameters.AddWithValue("scope", actor.ScopeId);
        command.Parameters.AddWithValue("organization", actor.OrganizationVersion);
        if (receipt is not null)
        {
            command.Parameters.AddWithValue("receipt", receipt);
        }
        var blocks = new List<AcceptedOptions>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            using var options = JsonDocument.Parse(reader.GetString(6));
            blocks.Add(new(reader.GetString(0), reader.GetString(1),
                new(reader.GetString(2), actor.OrganizationVersion, reader.GetString(3)),
                reader.GetString(4), reader.GetString(5), options.RootElement.Clone()));
        }

        return blocks;
    }

    private static string? Text(JsonElement value, string key) => value.GetProperty(key).GetString();
}
