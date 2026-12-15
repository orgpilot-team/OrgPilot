using OrgPilot.ChartPresentation.Contracts;
using OrgPilot.ChartPresentation.Validation;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination;

// Internal, Backend-established references only. This is not a client request DTO or an access grant.
internal sealed record TrustedAgentJobContext(string ActorId, string Resource, string Purpose,
    string ScopeId, string ScopeFingerprint, string? SnapshotId, string OrganizationVersion,
    string PolicyVersion, string ConfigurationVersion, string ContractVersion, string PromptVersion,
    IReadOnlyList<string> EvidenceRefs,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? SubjectRef = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? ConversationRef = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? QuestionText = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? QuestionMode = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? QuestionMeasure = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? QuestionRunId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    ChartIntent? QuestionChartIntent = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    ChartPolicy? QuestionChartPolicy = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? QuestionAuthorityOrganizationVersion = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    DateOnly? QuestionCalendarDate = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    DateOnly? QuestionReferenceDate = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    QuestionDateBounds? QuestionUnavailablePeriod = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? QuestionReportVersionRef = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? QuestionReportSelectedText = null);

internal sealed record QuestionDateBounds(DateOnly From, DateOnly Through);

internal enum AgentDependencyKind
{
    RequiresSuccess,
    RequiresCompletion
}

internal sealed record AgentJobDependency(string JobId, AgentDependencyKind Kind);

internal sealed record AgentJobRequest(string JobType, string WorkloadRef, string? RunId,
    string InputContextRef, TrustedAgentJobContext Context, DateTimeOffset DeadlineAt,
    IReadOnlyList<AgentJobDependency> Dependencies);

internal sealed record PreparedAgentJob(string JobId, string LogicalKey, string JobType, string? RunId,
    string InputContextRef, string TrustedContextJson, DateTimeOffset DeadlineAt, string TraceId,
    string DependenciesJson);

internal sealed record AgentJobFence(string JobId, int AttemptNumber, Guid LeaseToken);

internal sealed record LeasedAgentContext(string JobId, string JobType, string InputContextRef,
    TrustedAgentJobContext Context, string TraceId);
