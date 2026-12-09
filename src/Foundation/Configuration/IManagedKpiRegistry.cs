namespace OrgPilot.Foundation.Configuration;

public interface IManagedKpiRegistry
{
    Task<RegistryKpiDefinition?> ReadAsync(string definitionId, string receiptId, CancellationToken token);
    Task<string> ResolveManagementReceiptAsync(string id, OperationalThresholdProof proof, CancellationToken token);
    Task<ManagedKpiPreview> PreviewAsync(ManagedKpiDraft draft, string owner, string? baseDefinitionId,
        string? baseReceiptId, CancellationToken token);
    Task RegisterAsync(ManagedKpiPreview preview, CancellationToken token);
}
