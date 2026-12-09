namespace OrgPilot.Foundation.Configuration;

public interface IOperationalThresholdRegistry
{
    Task<OperationalThresholdPreview> PreviewAsync(OperationalThresholdRequest request,
        CancellationToken cancellationToken = default);
    Task<OperationalThresholdPreview> RegisterAsync(OperationalThresholdRequest request,
        string confirmedDefinitionId, CancellationToken cancellationToken = default);
}
