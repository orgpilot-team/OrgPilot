namespace OrgPilot.BackgroundWorker.Persistence.Models;

// Reference key only; the owning context manages the physical table.
internal sealed class EffectQueryRunKeyRow
{
    public string Id { get; set; } = null!;
}
