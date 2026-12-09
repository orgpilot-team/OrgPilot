namespace OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models;

internal sealed class ReportInputContextsRow
{
    public string ContextRef { get; set; } = null!;
    public string JobId { get; set; } = null!;
    public int Revision { get; set; }
    public string InputJson { get; set; } = null!;
    public string Provenance { get; set; } = null!;
    public string ContextHash { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
}
