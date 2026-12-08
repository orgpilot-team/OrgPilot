namespace OrgPilot.BackendApi.Modules.IdentityAccess.Persistence.Models;

internal sealed class AccessManagerBindingsRow
{
    public string Issuer { get; set; } = null!;
    public string Subject { get; set; } = null!;
    public string ManagerId { get; set; } = null!;
    public string LinkedBy { get; set; } = null!;
    public DateTimeOffset LinkedAt { get; set; }
}
