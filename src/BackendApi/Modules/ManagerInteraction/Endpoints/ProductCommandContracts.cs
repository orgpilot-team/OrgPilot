namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

// Public HTTP shapes for existing handlers; these types do not establish authorization.
internal sealed record ProductCommandError(string Code);
internal sealed record QuestionAdmissionView(string JobId);
internal sealed record DecisionWorklistResponse(DecisionWorklist Worklist, string? AntiforgeryToken,
    bool? OperationalDataAvailable = null);
internal sealed record DocumentUploadForm(string RequestId, string ReportId, string Text, IFormFile File);
