using System.Text.Json;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.Acceptance;

// Verifies that manager and configuration commands pass the same AccessPolicy boundary as reads,
// that a refused command never reaches the Configuration Service, and that every decision is audited.
internal static class CommandAuthorizationChecks
{
    internal static async Task RunAsync()
    {
        const string issuer = "https://orgpilot-evaluation.invalid";
        var snapshot = new EvidenceSnapshot("command-snapshot", "command-org", EvidenceProjectionVersion.Current);
        var organization = new OrganizationRevision(
            [new("ORG", null, "M01"), new("U_SAL", "ORG", "M02"), new("U_OPS", "ORG", "M03")],
            [new("T_SAL", "U_SAL", "M05"), new("T_WH", "U_OPS", "M07")],
            [new("M01", "ORG"), new("M02", "U_SAL"), new("M03", "U_OPS"), new("M05", "T_SAL"), new("M07", "T_WH")],
            [new("E01", "T_SAL")]);
        var projection = new EvidenceProjection(snapshot, organization);
        var identities = new ManagerIdentityResolver([
            new(issuer, "senior", "M01"), new(issuer, "unit", "M02"), new(issuer, "ops", "M03"),
            new(issuer, "team", "M05")
        ]);
        var receipts = new CommandReceiptProbe(projection);
        var audit = new AuditProbe();
        var service = new CommandAuthorizationService(identities, new AccessPolicy(), receipts, new AuditService(audit));
        var passed = 0;

        Task<CommandDecision> DecideAsync(string subject, CommandRequest request, string commandId = "command-1") =>
            service.AuthorizeAsync(new VerifiedLogin(issuer, subject), snapshot, request, commandId, default);

        var priority = new CommandRequest(CommandKind.ManagerPriority, CommandPurpose.ConfigureManagement, "ORG", "M01");
        var ownPriority = await DecideAsync("senior", priority);
        Check(ownPriority.Outcome == "authorized" && ownPriority.Grant?.ManagerId == "M01",
            "A senior manager may configure their own priority");
        Check((await DecideAsync("unit", priority)).Outcome == "refused_out_of_scope",
            "A unit manager cannot configure another manager's priority");
        Check((await DecideAsync("senior", priority with { ResourceId = "M02" })).Outcome == "refused_out_of_scope",
            "A priority change must match the target manager's scope");
        var unitPriority = priority with { ResourceId = "M02", ScopeId = "U_SAL" };
        Check((await DecideAsync("senior", unitPriority)).Outcome == "refused_out_of_scope",
            "Even a senior manager cannot change another manager's personal priority");
        var unitOwnPriority = await DecideAsync("unit", unitPriority);
        Check(unitOwnPriority.Outcome == "authorized" && unitOwnPriority.Grant?.ManagerId == "M02",
            "A unit manager can configure their own personal priority");

        var organizationRevision = new CommandRequest(CommandKind.OrganizationRevision,
            CommandPurpose.ConfigureManagement, "ORG", "ORG");
        Check((await DecideAsync("senior", organizationRevision)).Outcome == "authorized",
            "A senior manager may submit an organization revision");
        Check((await DecideAsync("unit", organizationRevision)).Outcome == "refused_out_of_scope",
            "A unit manager cannot submit an organization revision");
        Check((await DecideAsync("senior", organizationRevision with { ScopeId = "U_SAL" })).Outcome ==
            "refused_out_of_scope", "An organization revision is refused outside the organization scope");

        var threshold = new CommandRequest(CommandKind.KpiThreshold, CommandPurpose.ConfigureManagement, "T_SAL",
            "K_RSP_FRT_MED");
        Check((await DecideAsync("senior", threshold)).Outcome == "authorized",
            "The senior manager can revise a threshold in a subordinate team");
        Check((await DecideAsync("senior", threshold with { ScopeId = "unknown" })).Outcome == "refused_out_of_scope",
            "The senior manager cannot configure an unknown scope");
        var unitThreshold = await DecideAsync("unit", threshold);
        Check(unitThreshold.Outcome == "authorized" && unitThreshold.Grant?.EvaluationReplay == false,
            "A unit manager can request a Target/Warn change for an authorized subordinate team");
        Check((await DecideAsync("ops", threshold)).Outcome == "refused_out_of_scope",
            "A unit manager cannot revise a KPI threshold in another unit");
        var teamThreshold = await DecideAsync("team", threshold);
        Check(teamThreshold.Outcome == "authorized" && teamThreshold.Grant?.ManagerId == "M05",
            "A team supervisor can request a Target/Warn change for their own team");
        Check((await DecideAsync("unit", threshold with { ScopeId = "ORG" })).Outcome == "refused_out_of_scope",
            "A KPI threshold revision is refused at organization scope for a unit manager");

        var stale = snapshot with { PolicyVersion = "manager-read-projections-v0" };
        var staleDecision = await service.AuthorizeAsync(new VerifiedLogin(issuer, "senior"), stale, priority,
            "command-2", default);
        Check(staleDecision.Outcome == "refused_out_of_scope", "A stale policy version refuses every command");
        Check((await service.AuthorizeAsync(null, snapshot, priority, "command-3", default)).Outcome ==
            "refused_out_of_scope", "A command without a verified principal is refused");
        Check((await service.AuthorizeAsync(new VerifiedLogin(issuer, "unknown"), snapshot, priority, "command-4",
            default)).Outcome == "refused_out_of_scope", "An unmapped login cannot issue a command");
        Check((await DecideAsync("senior", priority with { ResourceId = new string('x', 101) })).Outcome ==
            "refused_out_of_scope", "An over-long command resource is refused before authorization");

        var authority = CommandAuthorizationService.AuthorityFor(ownPriority.Grant!);
        await authority.DemandAsync("M01", CandidateKind.ManagerPriority, "M01", default);
        Check(true, "A granted authority accepts its own actor, kind and resource");
        await ExpectRefusedAsync(() => authority.DemandAsync("M02", CandidateKind.ManagerPriority, "M01", default),
            "A granted authority refuses a different actor");
        await ExpectRefusedAsync(() => authority.DemandAsync("M01", CandidateKind.Organization, "M01", default),
            "A granted authority refuses a different command kind");
        await ExpectRefusedAsync(() => authority.DemandAsync("M01", CandidateKind.ManagerPriority, "M02", default),
            "A granted authority refuses a different resource");

        Check(receipts.Receipts.Count == 18 && receipts.Receipts.All(receipt => receipt.TraceId.Length == 32),
            "Every command decision persists a receipt with a correlation identifier");
        Check(receipts.Receipts.Any(receipt => receipt.Outcome == "refused_out_of_scope") &&
            receipts.Receipts.Count(receipt => receipt.Outcome == "authorized") == 6,
            "Refused and authorized decisions are both recorded");
        Check(audit.Events.Count == receipts.Receipts.Count && receipts.Receipts.Zip(audit.Events).All(pair =>
                pair.Second.Kind == AuditEventKind.CommandDecision && pair.First.TraceId == pair.Second.TraceId &&
                pair.First.Outcome == pair.Second.Outcome),
            "The live command service audits both authorized and refused decisions with the receipt trace");
        var policy = new AccessPolicy();
        var teamPriority = priority with { ScopeId = "T_SAL", ResourceId = "M05" };
        Check(policy.AuthorizeCommand(new("M05"), projection, teamPriority) is not null,
            "A team supervisor can set their own priority");
        Check(policy.AuthorizeCommand(new("M02"), projection, teamPriority) is null &&
            policy.AuthorizeCommand(new("M05"), projection, unitPriority) is null,
            "Personal priorities cannot be changed by a superior or subordinate");
        Check(policy.AuthorizeCommand(new("M01"), projection, threshold with { ScopeId = "ORG" }) is not null &&
            policy.AuthorizeCommand(new("M01"), projection, threshold with { ScopeId = "T_WH" }) is not null,
            "Senior operational authority covers the organization and existing descendants");
        Check(policy.AuthorizeCommand(new("M02"), projection, threshold with { ScopeId = "U_SAL" }) is not null &&
            policy.AuthorizeCommand(new("M05"), projection, threshold with { ScopeId = "U_SAL" }) is null &&
            policy.AuthorizeCommand(new("M05"), projection, threshold with { ScopeId = "T_WH" }) is null,
            "Subordinate operational authority is limited to the assigned scope and authorized teams");
        Check(policy.CanManageConfiguration(new("M01"), organization) &&
            !policy.CanManageConfiguration(new("M02"), organization) &&
            !policy.CanManageConfiguration(new("M05"), organization),
            "Advanced Management Center authority remains exclusively with the senior manager");
        Check(policy.AuthorizeEvaluationCommand(new("M05"), projection, threshold) is null,
            "Product team Target/Warn authority does not expand the provisional Replay grants");

        var unitAuthority = CommandAuthorizationService.AuthorityFor(unitOwnPriority.Grant!);
        await unitAuthority.DemandAsync("M02", CandidateKind.ManagerPriority, "M02", default);
        await ExpectRefusedAsync(() => unitAuthority.DemandAsync("M02", CandidateKind.ManagerPriority, "M05", default),
            "A unit priority grant cannot mutate a team supervisor's priority");
        foreach (var operational in new[] { unitThreshold.Grant!, teamThreshold.Grant! })
        {
            await ExpectRefusedAsync(() => CommandAuthorizationService.AuthorityFor(operational)
                    .DemandAsync(operational.ManagerId, CandidateKind.KpiDefinition, threshold.ResourceId, default),
                "A product Target/Warn grant cannot replace an entire definition or its SQL and critical rules");
        }
        var seniorOperational = policy.AuthorizeCommand(new("M01"), projection, threshold)!;
        await ExpectRefusedAsync(() => CommandAuthorizationService.AuthorityFor(seniorOperational)
                .DemandAsync("M01", CandidateKind.KpiDefinition, threshold.ResourceId, default),
            "A senior operational grant is not an advanced definition-edit grant");

        var replay = new EvidenceProjection(snapshot with { Id = "replay-test-day-1" }, organization);
        var replayDecision = await service.AuthorizePinnedReplayAsync(new("M01"), replay, priority, "replay-test", default);
        Check(replayDecision is { Outcome: "authorized", Grant.Snapshot.Id: "replay-test-day-1" } &&
              audit.Events[^1].SnapshotId == replay.Snapshot.Id,
            "Replay authorizes the trusted pinned organization before a read projection exists");
        Check((await service.AuthorizePinnedReplayAsync(new("M02"), replay, priority, "replay-denied", default))
            .Outcome == "refused_out_of_scope", "Replay also enforces the pinned manager's command scope");
        var replayThreshold = await service.AuthorizePinnedReplayAsync(new("M02"), replay, threshold,
            "replay-evaluation-scope", default);
        Check(replayThreshold is { Outcome: "authorized", Grant.EvaluationReplay: true },
            "The trusted evaluation replay still accepts its provisional unit threshold grant");
        await CommandAuthorizationService.AuthorityFor(replayThreshold.Grant!)
            .DemandAsync("M02", CandidateKind.KpiDefinition, threshold.ResourceId, default);
        Check(true, "A trusted Replay threshold grant retains its existing certified-variant path");
        Check((await service.AuthorizePinnedReplayAsync(new("M03"), replay, threshold, "replay-evaluation-denied", default))
            .Outcome == "refused_out_of_scope", "The evaluation replay still rejects a threshold outside the manager's unit");

        var redacted = AuditService.Redact(new(AuditEventKind.CommandDecision, "M01", snapshot.Id, "v1", "p1",
            "configuration", "configure-management", "ORG; DROP TABLE x", "authorized", "", "cmd-1", null,
            "SELECT * FROM secret", "not-a-trace", null));
        Check(redacted.ScopeId == "ORGDROPTABLEx" && redacted.TraceId == "" &&
            redacted.ValidatedSql == "SELECT * FROM secret" &&
            AuditService.Redact(new(AuditEventKind.EvidenceRead, "M01", snapshot.Id, "v1", "p1", "ad-hoc",
                "monitor-performance", "ORG", "available", "", null, null, new string('s', 2049), "t", null))
                .ValidatedSql is null,
            "Audit redaction strips unapproved characters, rejects a malformed trace and drops oversized SQL");

        Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");
        return;

        void Check(bool success, string name)
        {
            if (!success)
            {
                throw new InvalidDataException("Command authorization check failed: " + name);
            }

            passed++;
            Console.WriteLine("PASS " + name);
        }

        async Task ExpectRefusedAsync(Func<Task> action, string name)
        {
            try
            {
                await action();
                Check(false, name);
            }
            catch (UnauthorizedAccessException)
            {
                Check(true, name);
            }
        }
    }

    private sealed class CommandReceiptProbe(EvidenceProjection projection) : ICommandReceiptPort
    {
        internal List<CommandReceipt> Receipts { get; } = [];

        public Task<EvidenceProjection?> ReadProjectionAsync(string snapshotId, CancellationToken cancellationToken) =>
            Task.FromResult<EvidenceProjection?>(projection.Snapshot.Id == snapshotId ? projection : null);

        public Task RecordCommandAsync(CommandReceipt receipt, CancellationToken cancellationToken)
        {
            Receipts.Add(receipt);
            return Task.CompletedTask;
        }
    }
}
