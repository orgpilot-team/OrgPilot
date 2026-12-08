namespace OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models;

internal sealed class ReportValidationReceiptsRow
{
    public string ReceiptId { get; set; } = null!;
    public string JobId { get; set; } = null!;
    public int AttemptNumber { get; set; }
    public string CandidateRef { get; set; } = null!;
    public string CandidateHash { get; set; } = null!;
    public string InputContextRef { get; set; } = null!;
    public string ValidatorVersion { get; set; } = null!;
    public bool DeterministicPass { get; set; }
    public string FailedRules { get; set; } = null!;
    public string SemanticStatus { get; set; } = null!;
    public string? SemanticReason { get; set; }
    public string? ReviewCandidateRef { get; set; }
    public Guid? ReviewCallId { get; set; }
    public string Findings { get; set; } = null!;
    public string Provenance { get; set; } = null!;
    public string Status { get; set; } = null!;
    public string TraceId { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
}
