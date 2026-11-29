namespace OrgPilot.BackendApi.Modules.RunControl;

internal sealed class ReplayPredecessorException() : InvalidOperationException(
    "Cannot start the replay day while its predecessor chain is incomplete.");
