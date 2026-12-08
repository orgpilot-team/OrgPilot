namespace OrgPilot.BackendApi.Modules.Configuration.Models;

internal sealed class ConfigurationFirstInstallAuditRow
{
    public Guid AttemptId { get; set; }
    public Guid OperationId { get; set; }
    public string Issuer { get; set; } = null!;
    public string AdministratorSubject { get; set; } = null!;
    public string OrganizationId { get; set; } = null!;
    public string ManagerId { get; set; } = null!;
    public bool Confirmed { get; set; }
    public string Outcome { get; set; } = null!;
    public string TraceId { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
}
