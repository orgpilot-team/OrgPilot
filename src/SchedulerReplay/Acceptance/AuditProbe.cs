namespace OrgPilot.Acceptance;

// Acceptance checks assert that a decision is audited without needing a database.
internal sealed class AuditProbe : OrgPilot.BackendApi.Modules.IdentityAccess.IAuditStore
{
    internal List<OrgPilot.BackendApi.Modules.IdentityAccess.AuditEvent> Events { get; } = [];

    public Task AppendAsync(OrgPilot.BackendApi.Modules.IdentityAccess.AuditEvent auditEvent,
        CancellationToken cancellationToken)
    {
        Events.Add(auditEvent);
        return Task.CompletedTask;
    }
}
