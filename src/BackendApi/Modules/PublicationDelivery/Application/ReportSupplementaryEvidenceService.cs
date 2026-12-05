using System.Text.Json;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record EvidenceSelectionInput(string ModelInputJson, int MaximumRequests);
internal sealed record EvidenceSelectionOutcome(string Status, string? ResultJson);

// One Backend use case for admitted registered operations. No data or identity
// is supplied by Runtime other than the untrusted operation selector and fence.
internal sealed class ReportSupplementaryEvidenceService(IAgentJobRepository jobs,
    ReportAnalysisContextService contexts, ReportEvidenceService evidence, PostgreSqlSupplementaryEvidenceStore store)
{
    private static readonly Lazy<string> SelectionPrompt = new(() =>
        ReportModelRequestBinding.LoadPrompt("evidence-selection-v1.txt"));

    internal async Task<EvidenceSelectionInput?> PrepareSelectionAsync(AgentJobFence fence, string reportId,
        int ordinal, CancellationToken cancellationToken)
    {
        if (ordinal <= 0 || ordinal > ReportSupplementaryEvidenceRules.DefaultMaximumRequests ||
            await ReauthorizeRetainedAsync(fence, reportId, cancellationToken, ordinal) is not { } authorized ||
            ReportSupplementaryMetricProjection.ModelInput(authorized.Input.InputJson, authorized.Input.Requests)
                is not { } input)
        {
            return null;
        }

        return new(input, ReportSupplementaryEvidenceRules.DefaultMaximumRequests);
    }

    internal async Task<EvidenceSelectionOutcome?> ApplySelectionAsync(AgentJobFence fence, string reportId,
        int ordinal, Guid callId, string actualRequestJson, CancellationToken cancellationToken)
    {
        if (callId == Guid.Empty ||
            await PrepareSelectionAsync(fence, reportId, ordinal, cancellationToken) is not { } input ||
            await store.ReadSelectionAsync(fence, ordinal, callId, cancellationToken) is not { } selection ||
            ReportModelRequestBinding.Verify(actualRequestJson, selection.RequestHash, selection.Model,
                selection.OutputBound, SelectionPrompt.Value, "AnalyzerModelInput", input.ModelInputJson) is null)
        {
            return null;
        }

        // The selector comes only from the immutable provider completion. A
        // malformed selection settles as an invalid request, not an unbounded retry.
        var request = "{}";
        try
        {
            using var document = JsonDocument.Parse(selection.Completion);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && ReportMessageSchema.HasUniqueMembers(root) &&
                root.EnumerateObject().Count() == 1 && root.TryGetProperty("request_evidence", out var tool))
            {
                if (tool.ValueKind == JsonValueKind.Null)
                {
                    return new("finished", null);
                }

                request = tool.GetRawText();
            }
        }
        catch (JsonException)
        {
            // Preserve the original untrusted completion in the model ledger only.
        }

        var result = await RequestAsync(fence, reportId, ordinal, request, cancellationToken);
        return result is null ? null : new("settled", result);
    }

    internal async Task<string?> RequestAsync(AgentJobFence fence, string reportId, int ordinal,
        string requestJson, CancellationToken cancellationToken)
    {
        var job = await jobs.ReadLeasedContextAsync(fence, cancellationToken);
        if (job?.JobType != "AnalyzeSignal" || job.Context.SnapshotId is not { } snapshotId ||
            await contexts.PrepareForValidationAsync(fence, reportId, cancellationToken) is not { } context)
        {
            return null;
        }

        // Reserve before parsing or querying. Repeated logical calls reuse the
        // same reservation; invalid/denied selectors still consume a slot.
        var reservation = await store.ReserveAsync(fence, reportId, context, ordinal, requestJson,
            ReportSupplementaryEvidenceRules.DefaultMaximumRequests, cancellationToken);
        if (reservation.Status == "limit-reached")
        {
            return JsonSerializer.Serialize(new
            {
                schema_version = "1.0", request_id = fence.JobId + "/evidence-request/" + ordinal,
                status = "limit_reached", evidence = Array.Empty<object>(), evidence_refs = Array.Empty<string>(),
                truncated = false, message_fa = "سقف درخواست شواهد تکمیلی به پایان رسیده است."
            });
        }

        if (reservation.Status is not ("admitted" or "existing") || reservation.RequestId is not { } requestId)
        {
            return null;
        }

        var actor = new AuthenticatedManager(job.Context.ActorId);
        var snapshot = new EvidenceSnapshot(snapshotId, job.Context.OrganizationVersion, job.Context.PolicyVersion);
        var completed = await store.ReadCompletedAsync(fence, reportId, context, cancellationToken);
        var earlier = completed.Where(item => item.Ordinal < ordinal).ToArray();
        if (earlier.Length != ordinal - 1 || !earlier.Select(item => item.Ordinal).SequenceEqual(
                Enumerable.Range(1, ordinal - 1)))
        {
            return null;
        }

        var retainedResults = await ReplayAsync(earlier, context, actor, snapshot, fence, cancellationToken);
        if (retainedResults is null)
        {
            return null;
        }

        var actualRetained = ReportSupplementaryMetricProjection.Retained(context.Input.InputJson, retainedResults.Results);
        if (actualRetained is null)
        {
            return null;
        }

        var result = await PrepareAsync(requestId, requestJson, actor, snapshot, context.Cutoff, fence,
            actualRetained, cancellationToken);
        return result is null ? null :
            await store.CompleteAsync(fence, reportId, context, ordinal, requestId, result, cancellationToken);
    }

    // Reconstruct all completed evidence from the durable journal, not from
    // Runtime-provided IDs or a checkpoint. This is not yet a sealed model
    // input: the final dispatch must bind the complete journal atomically.
    internal async Task<CumulativeAnalysisInput?> RebuildRetainedAsync(AgentJobFence fence, string reportId,
        CancellationToken cancellationToken) =>
        (await ReauthorizeRetainedAsync(fence, reportId, cancellationToken))?.Input;

    internal async Task<SealedAnalysisInput?> SealRetainedAsync(AgentJobFence fence, string reportId,
        CancellationToken cancellationToken)
    {
        var authorized = await ReauthorizeRetainedAsync(fence, reportId, cancellationToken);
        if (authorized is null || await store.SealAsync(fence, reportId, authorized.Context,
                authorized.Input, authorized.Proofs, cancellationToken) is not { } sealedInput ||
            ReportSupplementaryMetricProjection.ModelInput(sealedInput.InputJson, authorized.Input.Requests) is not { } modelInput)
        {
            return null;
        }

        return sealedInput with { ModelInputJson = modelInput };
    }

    internal async Task<AuthorizedAnalysisInput?> PrepareSealedForValidationAsync(AgentJobFence fence,
        string reportId, string expectedContextRef, CancellationToken cancellationToken)
    {
        var authorized = await ReauthorizeRetainedAsync(fence, reportId, cancellationToken);
        if (authorized is null ||
            await store.SealAsync(fence, reportId, authorized.Context, authorized.Input, authorized.Proofs,
                cancellationToken) is not { } sealedInput || sealedInput.ContextRef != expectedContextRef ||
            ReportSupplementaryMetricProjection.ModelInput(sealedInput.InputJson, authorized.Input.Requests) is not { } modelInput)
        {
            return null;
        }

        return authorized.Context with
        {
            Input = new(sealedInput.InputJson, sealedInput.ContextHash),
            ProvenanceJson = authorized.Input.ProvenanceJson,
            ModelInputJson = modelInput
        };
    }

    private sealed record ReauthorizedInput(AuthorizedAnalysisInput Context, CumulativeAnalysisInput Input,
        IReadOnlyDictionary<string, Guid?> Proofs);

    private sealed record ReauthorizedResults(List<string> Results, Dictionary<string, Guid?> Proofs);

    private async Task<ReauthorizedInput?> ReauthorizeRetainedAsync(AgentJobFence fence, string reportId,
        CancellationToken cancellationToken, int? beforeOrdinal = null)
    {
        var job = await jobs.ReadLeasedContextAsync(fence, cancellationToken);
        if (job?.JobType != "AnalyzeSignal" || job.Context.SnapshotId is not { } snapshotId ||
            await contexts.PrepareForValidationAsync(fence, reportId, cancellationToken) is not { } context)
        {
            return null;
        }

        var completed = await store.ReadCompletedAsync(fence, reportId, context, cancellationToken);
        if (beforeOrdinal is { } ordinal)
        {
            completed = completed.Where(item => item.Ordinal < ordinal).ToArray();
            if (completed.Count != ordinal - 1)
            {
                return null;
            }
        }

        var actor = new AuthenticatedManager(job.Context.ActorId);
        var snapshot = new EvidenceSnapshot(snapshotId, job.Context.OrganizationVersion, job.Context.PolicyVersion);
        var replayed = await ReplayAsync(completed, context, actor, snapshot, fence, cancellationToken);
        if (replayed is null || await jobs.ReadLeasedContextAsync(fence, cancellationToken) is null)
        {
            return null;
        }

        var input = ReportSupplementaryMetricProjection.Expand(context, completed);
        return input is null ? null : new(context, input, replayed.Proofs);
    }

    private async Task<ReauthorizedResults?> ReplayAsync(IReadOnlyList<CompletedSupplementaryRequest> completed,
        AuthorizedAnalysisInput context, AuthenticatedManager actor, EvidenceSnapshot snapshot, AgentJobFence fence,
        CancellationToken cancellationToken)
    {
        if (!completed.Select(item => item.Ordinal).SequenceEqual(Enumerable.Range(1, completed.Count)))
        {
            return null;
        }

        var retainedResults = new List<string>();
        var proofs = new Dictionary<string, Guid?>(StringComparer.Ordinal);
        foreach (var previous in completed)
        {
            var retained = ReportSupplementaryMetricProjection.Retained(context.Input.InputJson, retainedResults);
            if (retained is null)
            {
                return null;
            }

            var replayed = await PrepareAsync(previous.RequestId, previous.RequestJson, actor, snapshot,
                context.Cutoff, fence, retained, cancellationToken);
            if (replayed is null || !EqualJson(replayed.ResultJson, previous.ResultJson) ||
                !EqualJson(replayed.ProvenanceJson, previous.ProvenanceJson))
            {
                return null;
            }

            retainedResults.Add(previous.ResultJson);
            proofs.Add(previous.RequestId, replayed.ReadReceipt);
        }

        return new(retainedResults, proofs);
    }

    private async Task<PreparedSupplementaryResult?> PrepareAsync(string requestId, string? requestJson,
        AuthenticatedManager actor, EvidenceSnapshot snapshot, DateOnly cutoff, AgentJobFence fence,
        IReadOnlyDictionary<string, JsonElement> retained, CancellationToken cancellationToken)
    {
        if (await jobs.ReadLeasedContextAsync(fence, cancellationToken) is null)
        {
            return null;
        }

        var selector = requestJson is null ? null : ReportSupplementaryEvidenceRules.Parse(requestJson, cutoff);
        var selection = selector is null ? null : ReportSupplementaryEvidenceRules.MetricSelection(selector);
        // Only operations with an implemented, authorized source path may
        // execute. Later adapters extend this dispatch without new job types.
        var read = selection is null
            ? new RegisteredMetricRead(Guid.NewGuid(), "invalid_request", [], false)
            : await evidence.ReadRegisteredMetricsForActorAsync(actor, snapshot, selection, fence, cancellationToken);
        return ReportSupplementaryMetricProjection.Build(requestId, read, retained);
    }

    private static bool EqualJson(string left, string right)
    {
        using var first = JsonDocument.Parse(left);
        using var second = JsonDocument.Parse(right);
        return JsonElement.DeepEquals(first.RootElement, second.RootElement);
    }
}
