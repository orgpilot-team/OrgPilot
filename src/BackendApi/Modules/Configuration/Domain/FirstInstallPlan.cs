using System.Text.Json;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

// Day zero is a pre-business-day origin, not a calendar date or an analytical snapshot.
// The initial revision is visible at every valid product business ordinal after completion.
internal sealed record FirstInstallPlan(Guid OperationId, string Issuer, string AdministratorSubject,
    string OrganizationName, string ManagerName, string Username)
{
    internal const string CommandId = "bootstrap:initial-organization";
    internal const string RootId = "ORG";
    internal string ManagerId => "manager-" + OperationId.ToString("N");

    internal bool IsValid() =>
        OperationId != Guid.Empty && Bounded(Issuer, 512) && Bounded(AdministratorSubject, 255) &&
        Bounded(OrganizationName, 200) && Bounded(ManagerName, 200) && Bounded(Username, 100) &&
        Username == Username.ToLowerInvariant() &&
        Username.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    internal ConfigurationCandidate BuildCandidate(bool includeLevels = true)
    {
        if (!IsValid())
        {
            throw new ArgumentException("Invalid first-install organization or account details.");
        }

        var revision = new OrganizationRevision([new(RootId, null, ManagerId)
            { LevelId = includeLevels ? OrganizationHierarchy.OrganizationLevel : null }], [],
            [new(ManagerId, RootId)], [])
        {
            LevelDefinitions = includeLevels ? OrganizationHierarchy.DefaultLevels : null
        };
        var candidate = new ConfigurationCandidate("", CandidateKind.Organization, RootId, 0, 1,
            "account-admin:" + AdministratorSubject, CommandId, JsonSerializer.Serialize(revision));
        return candidate with { Id = ConfigurationFingerprint.Of(candidate) };
    }

    private static bool Bounded(string value, int length) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= length &&
        value == value.Trim() && !value.Any(char.IsControl);
}
