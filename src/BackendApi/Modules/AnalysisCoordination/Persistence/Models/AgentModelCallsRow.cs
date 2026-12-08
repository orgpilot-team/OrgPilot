namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models;

internal sealed class AgentModelCallsRow
{
    public Guid CallId { get; set; }
    public string RunId { get; set; } = null!;
    public string JobId { get; set; } = null!;
    public int AttemptNumber { get; set; }
    public string StepKey { get; set; } = null!;
    public int Ordinal { get; set; }
    public string RequestHash { get; set; } = null!;
    public string Provider { get; set; } = null!;
    public string Model { get; set; } = null!;
    public int InputBound { get; set; }
    public int OutputBound { get; set; }
    public decimal InputRate { get; set; }
    public decimal OutputRate { get; set; }
    public decimal ReservedUsd { get; set; }
    public decimal ChargedUsd { get; set; }
    public int? InputTokens { get; set; }
    public int? OutputTokens { get; set; }
    public string State { get; set; } = null!;
    public bool Retryable { get; set; }
    public string? FailureCode { get; set; }
    public string? Completion { get; set; }
    public int? LatencyMs { get; set; }
    public string TraceId { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}
