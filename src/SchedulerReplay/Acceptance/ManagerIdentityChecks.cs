using System.Text.Json;
using Microsoft.Extensions.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.Acceptance;

internal static class ManagerIdentityChecks
{
    internal static async Task RunAsync()
    {
        const string issuer = "https://evaluation.invalid";
        const string subject = "warehouse-demo";
        var configuration = new Dictionary<string, string?>
        {
            ["ManagerIdentity:Bindings:0:Issuer"] = issuer,
            ["ManagerIdentity:Bindings:0:Subject"] = subject,
            ["ManagerIdentity:Bindings:0:ManagerId"] = "M07"
        };
        var identities = ManagerIdentityConfiguration.Bind(new ConfigurationBuilder()
            .AddInMemoryCollection(configuration).Build());
        var snapshot = new EvidenceSnapshot("test-snapshot", "test-org", EvidenceProjectionVersion.Current);
        var projection = new EvidenceProjection(snapshot, new OrganizationRevision(
            [new("ORG", null, "M01"), new("U_OPS", "ORG", "M03")], [new("T_WH", "U_OPS", "M07")],
            [new("M01", "ORG"), new("M03", "U_OPS"), new("M07", "T_WH")], []));
        var query = new QueryProbe(projection);
        var service = new ScopedEvidenceService(identities, new AccessPolicy(), query);
        var login = new VerifiedLogin(issuer, subject);
        var workload = new EvidenceRequest(EvidenceResource.Workload, EvidencePurpose.ManageWorkload, "T_WH");
        var passes = 0;

        var ownTeam = await service.ReadAsync(login, snapshot, workload, default);
        Check(ownTeam.Outcome == "available" && query.LastGrant?.ManagerId == "M07" &&
            query.LastReceipt?.ManagerId == "M07", "The configured login reaches the policy and receipt as its mapped manager");

        var company = await service.ReadAsync(login, snapshot,
            new(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, "ORG"), default);
        Check(company.Outcome == "refused_out_of_scope" && query.Reads == 1,
            "The pinned organization supplies the role and company-wide access is denied to the mapped supervisor");

        var projectionReads = query.ProjectionReads;
        foreach (var unknown in new VerifiedLogin?[] { null, new(issuer, "M07"), new("https://other.invalid", subject) })
        {
            var denied = await service.ReadAsync(unknown, snapshot, workload, default);
            Check(denied.Outcome == "refused_out_of_scope" && denied.Rows.Count == 0 &&
                query.ProjectionReads == projectionReads && query.LastReceipt?.ManagerId == "",
                "Unmapped or absent login is denied before reading evidence");
        }

        var empty = ManagerIdentityConfiguration.Bind(new ConfigurationBuilder().Build());
        Check(empty.Resolve(login) is null, "Empty configuration has no implicit manager binding");
        configuration["ManagerIdentity:Bindings:1:Issuer"] = issuer;
        configuration["ManagerIdentity:Bindings:1:Subject"] = subject;
        configuration["ManagerIdentity:Bindings:1:ManagerId"] = "M01";
        var rejected = false;
        try
        {
            ManagerIdentityConfiguration.Bind(new ConfigurationBuilder().AddInMemoryCollection(configuration).Build());
        }
        catch (InvalidOperationException exception) when (exception.Message.Contains("exactly one", StringComparison.Ordinal))
        {
            rejected = true;
        }

        Check(rejected, "Duplicate issuer and subject configuration is rejected");
        Console.WriteLine($"Passed: {passes}, Failed: 0, Skipped: 0");

        void Check(bool condition, string name)
        {
            if (!condition)
            {
                throw new InvalidOperationException(name);
            }

            passes++;
            Console.WriteLine($"PASS {name}");
        }
    }

    private sealed class QueryProbe(EvidenceProjection projection) : IScopedQueryPort
    {
        internal int ProjectionReads { get; private set; }
        internal int Reads { get; private set; }
        internal EvidenceGrant? LastGrant { get; private set; }
        internal EvidenceReadReceipt? LastReceipt { get; private set; }

        public Task<EvidenceProjection?> ReadProjectionAsync(string snapshotId, CancellationToken cancellationToken)
        {
            ProjectionReads++;
            return Task.FromResult<EvidenceProjection?>(projection);
        }

        public Task<IReadOnlyList<JsonElement>> ReadAsync(EvidenceGrant grant, CancellationToken cancellationToken)
        {
            LastGrant = grant;
            Reads++;
            return Task.FromResult<IReadOnlyList<JsonElement>>([JsonSerializer.SerializeToElement(new { open_tasks = 1 })]);
        }

        public Task RecordAsync(EvidenceReadReceipt receipt, CancellationToken cancellationToken)
        {
            LastReceipt = receipt;
            return Task.CompletedTask;
        }
    }
}
