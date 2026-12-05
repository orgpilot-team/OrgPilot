using System.Text.Json;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record AuthorizedAnalysisInput(StoredAnalysisInput Input, Guid AuthorizationReceipt, DateOnly Cutoff,
    string ProvenanceJson, string? ModelInputJson = null);

internal sealed class ReportAnalysisContextService(IAgentJobRepository jobs, AgentReportEvidenceService evidence,
    ReportEvidenceService definitions, PostgreSqlAnalysisInputStore inputs)
{
    internal async Task<StoredAnalysisInput?> PrepareAsync(AgentJobFence fence, string reportId,
        CancellationToken cancellationToken) =>
        (await PrepareForValidationAsync(fence, reportId, cancellationToken))?.Input;

    internal async Task<AuthorizedAnalysisInput?> PrepareForValidationAsync(AgentJobFence fence, string reportId,
        CancellationToken cancellationToken)
    {
        var job = await jobs.ReadLeasedContextAsync(fence, cancellationToken);
        if (job?.JobType != "AnalyzeSignal")
        {
            return null;
        }

        var read = await evidence.ReadAsync(fence, reportId, cancellationToken);
        if (ReportAnalysisProjection.Select(job, read) is not { } anchor ||
            await definitions.ReadDefinitionForActorAsync(new(job.Context.ActorId), read.Evidence!.Snapshot,
                anchor.Metric, cancellationToken) is not { } definition ||
            ReportAnalysisProjection.Build(job, read, definition) is not { } input)
        {
            return null;
        }

        // Every observed metric in the exact model projection needs a Worker
        // recomputation receipt under the current recipient's pinned grant.
        using var document = JsonDocument.Parse(input.InputJson);
        var references = document.RootElement.GetProperty("evidence").EnumerateArray()
            .Where(item => item.GetProperty("kind").GetString() == "metric" &&
                item.GetProperty("payload").GetProperty("query_id").ValueKind == JsonValueKind.String)
            .Select(item => (ScopeId: item.GetProperty("entity_id").GetString()!,
                QueryId: item.GetProperty("payload").GetProperty("query_id").GetString()!))
            .Distinct().ToArray();
        if (!await definitions.VerifyReportQueriesForActorAsync(new(job.Context.ActorId),
                read.Evidence!.Snapshot, references, cancellationToken))
        {
            return null;
        }

        // The atomic store rechecks the fence, current receipt, actual persisted occurrence
        // and exact query points. The returned bytes are the immutable model input, not a
        // second live read or a request supplied by the Runtime.
        var stored = await inputs.StoreAsync(fence, input, read.QueryId, cancellationToken);
        return stored is null ? null : new(stored, read.QueryId, read.Canonical!.Report.Cutoff, input.ProvenanceJson);
    }
}
