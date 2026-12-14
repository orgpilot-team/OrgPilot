namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal interface IReportPublicationStore
{
    Task<PublishedReportVersion?> ReadAsync(string runId, string reportId, CancellationToken token);
    Task<PublishedReportVersion?> ReadExistingRecoveryAsync(string runId, string reportId, CancellationToken token);
    Task<PublishedReportVersion> PublishAsync(string runId, string reportId, string payload,
        string traceId, FinalReportValidation validation, string? predecessorRef, string? chartJson, string? chartHash, string? selectedOptions,
        CancellationToken token, bool recovery = false);
}
