namespace OrgPilot.BackendApi.Modules.Configuration.Models;

internal sealed class ConfigurationFirstInstallRow
{
    public bool Singleton { get; set; }
    public Guid OperationId { get; set; }
    public Guid ProviderMarker { get; set; }
    public string Issuer { get; set; } = null!;
    public string AdministratorSubject { get; set; } = null!;
    public string OrganizationName { get; set; } = null!;
    public string ManagerName { get; set; } = null!;
    public string Username { get; set; } = null!;
    public string ManagerId { get; set; } = null!;
    public string ReservationTraceId { get; set; } = null!;
    public DateTimeOffset ReservedAt { get; set; }
    public string? ProviderSubject { get; set; }
    public string? CandidateId { get; set; }
    public DateTimeOffset? BoundAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}
