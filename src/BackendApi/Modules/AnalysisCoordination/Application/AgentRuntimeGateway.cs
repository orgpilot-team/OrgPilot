using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using OrgPilot.Foundation.Observability;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination;

internal sealed class AgentRuntimeGateway(IAgentJobRepository repository, ILogger<AgentRuntimeGateway> logger)
{
    private static readonly JsonSerializerOptions ContextJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    // The calling use case must first establish authorization and resolve immutable source references.
    // No HTTP endpoint accepts this contract from a manager or the model.
    internal static string GetJobId(AgentJobRequest request) => Prepare(request, "identity-only").JobId;

    internal async Task<IReadOnlyList<string>> CommitAsync(IReadOnlyList<AgentJobRequest> requests,
        CancellationToken cancellationToken)
    {
        if (requests.Count == 0)
        {
            return [];
        }

        using var activity = FoundationObservability.Activities
            .StartActivity("agent.jobs.commit", ActivityKind.Internal);
        var traceId = Activity.Current?.TraceId.ToHexString() ?? ActivityTraceId.CreateRandom().ToHexString();
        var prepared = requests.Select(request => Prepare(request, traceId)).ToArray();
        if (prepared.Select(job => job.JobId).Distinct(StringComparer.Ordinal).Count() != prepared.Length)
        {
            throw new InvalidDataException("A committed Agent Job plan cannot contain duplicate logical jobs.");
        }

        var committed = await repository.CommitAsync(prepared, cancellationToken);
        foreach (var job in prepared)
        {
            logger.LogInformation("Committed Agent Job {JobId} of type {JobType}.", job.JobId, job.JobType);
        }

        // Wake-up delivery is optional. Runtime polling is the authoritative discovery path.
        return committed;
    }

    private static PreparedAgentJob Prepare(AgentJobRequest request, string traceId)
    {
        var context = request.Context;
        if (new[]
            {
                request.JobType, request.WorkloadRef, request.InputContextRef, context.ActorId, context.Resource,
                context.Purpose, context.ScopeId, context.ScopeFingerprint, context.OrganizationVersion,
                context.PolicyVersion, context.ConfigurationVersion, context.ContractVersion, context.PromptVersion
            }.Any(string.IsNullOrWhiteSpace)
            || (request.RunId is not null && string.IsNullOrWhiteSpace(request.RunId))
            || (context.SnapshotId is not null && string.IsNullOrWhiteSpace(context.SnapshotId))
            || (context.SubjectRef is not null && string.IsNullOrWhiteSpace(context.SubjectRef))
            || context.EvidenceRefs.Any(string.IsNullOrWhiteSpace)
            || context.EvidenceRefs.Distinct(StringComparer.Ordinal).Count() != context.EvidenceRefs.Count
            || (request.JobType is "AnalyzeSignal" or "WriteManagerReport" && context.SnapshotId is null))
        {
            throw new InvalidDataException("Agent Job requires complete trusted pinned context references.");
        }

        if (request.Dependencies.Any(dependency => string.IsNullOrWhiteSpace(dependency.JobId))
            || request.Dependencies.Select(dependency => dependency.JobId)
                .Distinct(StringComparer.Ordinal).Count() != request.Dependencies.Count)
        {
            throw new InvalidDataException("Agent Job dependencies must identify unique prerequisites.");
        }

        // The logical identity excludes trace, operational deadline and dependency mutations.
        // PostgreSQL rejects a changed deadline or dependency plan for an existing identity.
        var logicalKey = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            request.JobType,
            request.WorkloadRef,
            request.RunId,
            request.InputContextRef,
            request.Context
        }, ContextJson)));
        var jobId = "agent-" + logicalKey;
        if (request.Dependencies.Any(dependency => dependency.JobId == jobId))
        {
            throw new InvalidDataException("An Agent Job cannot depend on itself.");
        }

        var dependencies = request.Dependencies.OrderBy(dependency => dependency.JobId, StringComparer.Ordinal)
            .Select(dependency => new
            {
                job_id = dependency.JobId,
                kind = dependency.Kind switch
                {
                    AgentDependencyKind.RequiresSuccess => "requires_success",
                    AgentDependencyKind.RequiresCompletion => "requires_completion",
                    _ => throw new InvalidDataException("Unsupported Agent Job dependency kind.")
                }
            });
        return new(jobId, logicalKey, request.JobType, request.RunId, request.InputContextRef,
            JsonSerializer.Serialize(context, ContextJson), request.DeadlineAt.ToUniversalTime(), traceId,
            JsonSerializer.Serialize(dependencies));
    }
}
