using Microsoft.Extensions.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.Acceptance;

internal static class ProductReplaySelectionChecks
{
    internal static void Run()
    {
        var settings = new ConfigurationManager();
        Check(ProductReplaySelection.Bind(settings, isDevelopment: true) is null, "The replay selection must be opt-in.");
        settings["ProductApi:ReplayId"] = new string('a', 64);
        CheckRejected(settings, isDevelopment: true);
        settings["ProductApi:ReplayLastDropDay"] = "60";
        CheckRejected(settings, isDevelopment: false);
        var selection = ProductReplaySelection.Bind(settings, isDevelopment: true);
        Check(selection?.LastDropDay == 60, "The explicitly selected replay bound was lost.");
        settings["ProductApi:ReplayLastDropDay"] = "2147483647";
        CheckRejected(settings, isDevelopment: true);

        var replay = new OrganizationRevision([new("ORG", null, "senior"), new("unit", "ORG", "unit-manager")],
            [new("team", "unit", "supervisor")],
            [new("senior", "ORG"), new("unit-manager", "unit"), new("supervisor", "team")], []);
        var current = replay with { Teams = [.. replay.Teams, new("extra", "unit", "new-supervisor")],
            Managers = [.. replay.Managers, new("new-supervisor", "extra")] };
        Check(ProductReplaySelection.IsCoveredByCurrentOrganization(replay, current),
            "An approved addition must not hide data from managers with unchanged assignments.");
        Check(!ProductReplaySelection.IsCoveredByCurrentOrganization(current, replay),
            "The selected replay must not introduce additional authority.");
        Check(!ProductReplaySelection.IsCoveredByCurrentOrganization(replay, current with
        {
            Teams = [replay.Teams[0] with { UnitId = "ORG" }, current.Teams[1]]
        }), "A historical team must not cross a current ownership boundary.");
        Check(!ProductReplaySelection.IsCoveredByCurrentOrganization(replay, current with
        {
            Managers = [new("senior", "ORG"), new("unit-manager", "unit"), new("supervisor", "extra")]
        }), "A moved manager must not retain historical authority.");
        Console.WriteLine("Product replay configuration and current-organization authority checks passed.");
    }

    private static void CheckRejected(IConfiguration settings, bool isDevelopment)
    {
        try
        {
            _ = ProductReplaySelection.Bind(settings, isDevelopment);
        }
        catch (InvalidOperationException)
        {
            return;
        }
        throw new InvalidOperationException("The invalid replay selection was accepted.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
