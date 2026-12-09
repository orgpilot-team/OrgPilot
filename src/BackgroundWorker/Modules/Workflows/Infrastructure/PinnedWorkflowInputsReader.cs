using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.VisualBasic.FileIO;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Configuration;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackgroundWorker.Modules.Workflows;

public sealed record ApprovedReportConfiguration(OrganizationRevision? Organization, IReadOnlyList<ManagerPriority> Priorities);

public interface IApprovedReportConfigurationReader
{
    Task<ApprovedReportConfiguration> ReadPinnedAsync(ConfigurationVersionReferences references,
        CancellationToken cancellationToken);
}

public sealed record WorkflowStageRule(string WorkflowId, string WorkflowName, int Stage, string Label,
    string FromEvent, string ToEvent, decimal? SlaHours, bool SlaByPromise, decimal? TargetMedianHours,
    string ScopeId, string OwnerId, string WorkflowOwnerId, string OwnerKpiId);

public sealed record PinnedWorkflowInputs(ReportOrganization Organization, IReadOnlyList<WorkflowStageRule> Stages,
    IReadOnlyList<ManagerPriority> Priorities);

public sealed class PinnedWorkflowInputsReader(IProtectedFileArchive archive, IApprovedReportConfigurationReader configuration)
{
    // R1–R8 are maintained as Persian prose. A changed version requires a matching implementation.
    private const string RulesHash = "aef96dba892c508c32f2664a1423d4fbf6b4e1ed439d54f248f0f108ffb1ebf3";
    private static readonly IReadOnlyDictionary<string, string[]> StageOwnerKpis = new Dictionary<string, string[]>
    {
        ["WF1"] = ["K_SAL_PAYFAIL", "K_WH_PICK_MED", "K_SHP_HANDOVER_MED", "K_SHP_ONTIME", "K_RSP_TICKETS"],
        ["WF2"] = ["K_CMP_RES_MED", "K_WH_INSPECT_MED", "K_CMP_RES_48H_PCT"],
        ["WF3"] = ["K_DIG_LEADS", "K_ENT_FC_SLA", "K_ENT_FC_SLA", "K_ENT_PIPELINE"]
    };

    public async Task<PinnedWorkflowInputs> ReadAsync(DailySnapshot snapshot,
        IReadOnlyDictionary<string, KpiDefinition> definitions, CancellationToken cancellationToken)
    {
        var sources = snapshot.Versions.Sources
            ?? throw new InvalidDataException("The snapshot must reference archived workflow definitions, signal policy, and organization inputs.");
        var active = snapshot.Versions.ActiveConfiguration
            ?? throw new InvalidDataException("The snapshot is missing pinned report configuration references.");
        var rules = await ReadCsvAsync(sources.EscalationRules, "rule_id rule_fa", cancellationToken);
        var text = string.Join('\n', rules.OrderBy(r => r[0], StringComparer.Ordinal).Select(r => $"{r[0]}={r[1]}"));
        if (Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))) != RulesHash)
        {
            throw new InvalidDataException("No signal engine is registered for the pinned escalation rules.");
        }

        var approved = await configuration.ReadPinnedAsync(active, cancellationToken);
        if (snapshot.Versions.ProductRegistryOnly && approved.Organization is null)
        {
            throw new InvalidDataException("Product reports require the approved organization; no dataset fallback.");
        }
        var organization = new ReportOrganization(approved.Organization ??
            await ReadBaselineOrganizationAsync(snapshot.Versions.BaselineOrganizationDay ?? snapshot.ReportDay,
                sources, cancellationToken));
        var rows = await ReadCsvAsync(sources.WorkflowDefinitions,
            "workflow_id name_fa owner units stage_order stage from_event to_event sla_hours stage_target_median_h",
            cancellationToken);
        // Evaluation workflow mappings stay mandatory in Replay. In product
        // registry mode a workflow is reconstructable only if all its mapped
        // measures are enabled; never fabricate a missing stage or owner.
        var unavailable = snapshot.Versions.ProductRegistryOnly
            ? StageOwnerKpis.Where(pair => pair.Value.Any(id => !definitions.ContainsKey(id)))
                .Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
        var stages = new List<WorkflowStageRule>(rows.Count);
        foreach (var row in rows)
        {
            var ordinal = int.Parse(row[4], CultureInfo.InvariantCulture);
            if (!StageOwnerKpis.TryGetValue(row[0], out var kpis) || ordinal < 1 || ordinal > kpis.Length)
            {
                throw new InvalidDataException("Unknown workflow stage.");
            }

            if (unavailable.Contains(row[0]))
            {
                continue;
            }
            var definition = definitions[kpis[ordinal - 1]];
            var owner = organization.Owner(definition.EntityId)
                ?? throw new InvalidDataException($"No active scope for workflow stage KPI {definition.KpiId}.");
            if (approved.Organization is null && (owner != definition.Owner || row[2] != organization.Executive))
            {
                throw new InvalidDataException("Workflow or stage owner contradicts the baseline organization.");
            }

            var usesPromise = row[8] == "promised_by";
            var sla = usesPromise ? null : Number(row[8]);
            var target = Number(row[9]);
            if (sla <= 0 || target <= 0 || (usesPromise && (row[0], ordinal) != ("WF1", 4)))
            {
                throw new InvalidDataException("Invalid workflow stage SLA or target.");
            }

            stages.Add(new(row[0], row[1], ordinal, row[5], row[6], row[7], sla, usesPromise,
                target, definition.EntityId, owner, organization.Executive, definition.KpiId));
        }
        foreach (var (workflow, kpis) in StageOwnerKpis)
        {
            if (unavailable.Contains(workflow))
            {
                continue;
            }
            if (!stages.Where(stage => stage.WorkflowId == workflow).Select(stage => stage.Stage).Order()
                    .SequenceEqual(Enumerable.Range(1, kpis.Length)))
            {
                throw new InvalidDataException($"Incomplete or duplicate workflow stages for {workflow}.");
            }
        }

        return new(organization, stages.OrderBy(x => x.WorkflowId, StringComparer.Ordinal).ThenBy(x => x.Stage).ToArray(),
            approved.Priorities);
    }

    private async Task<OrganizationRevision> ReadBaselineOrganizationAsync(int day, SnapshotInputReferences sources,
        CancellationToken cancellationToken)
    {
        var units = await ReadCsvAsync(sources.Units, "unit_id name_fa parent_id manager_id", cancellationToken);
        var teams = await ReadCsvAsync(sources.Teams,
            "team_id name_fa unit_id supervisor_id effective_from_day effective_from_date", cancellationToken);
        var managers = await ReadCsvAsync(sources.Managers,
            "manager_id role_fa scope_entity name_fa level effective_from_day", cancellationToken);
        var staff = await ReadCsvAsync(sources.Staff, "staff_id name_fa team_id effective_from_day effective_to_day",
            cancellationToken);
        return new(units.Select(r => new OrganizationUnit(r[0], r[2] == "" ? null : r[2], r[3])).ToArray(),
            teams.Where(r => int.Parse(r[4], CultureInfo.InvariantCulture) <= day)
                .Select(r => new OrganizationTeam(r[0], r[2], r[3])).ToArray(),
            managers.Where(r => int.Parse(r[5], CultureInfo.InvariantCulture) <= day)
                .Select(r => new OrganizationManager(r[0], r[2])).ToArray(),
            staff.Where(r => int.Parse(r[3], CultureInfo.InvariantCulture) <= day &&
                    (r[4] == "" || day <= int.Parse(r[4], CultureInfo.InvariantCulture)))
                .Select(r => new OrganizationStaff(r[0], r[2])).ToArray());
    }

    private async Task<List<string[]>> ReadCsvAsync(ArchiveReference reference, string schema, CancellationToken cancellationToken)
    {
        await using var stream = await archive.OpenVerifiedAsync(reference, cancellationToken);
        using var reader = new TextFieldParser(stream, new UTF8Encoding(false, true), false, true);
        reader.SetDelimiters(",");
        reader.TrimWhiteSpace = false;
        var header = reader.ReadFields() ?? throw new InvalidDataException("Missing workflow input header.");
        header[0] = header[0].TrimStart('\uFEFF');
        if (!header.SequenceEqual(schema.Split(' ')))
        {
            throw new InvalidDataException("Unknown workflow input schema.");
        }

        var rows = new List<string[]>();
        while (!reader.EndOfData)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.ReadFields() is not { } row || row.Length != header.Length)
            {
                throw new InvalidDataException("Malformed workflow input.");
            }

            rows.Add(row);
        }
        return rows;
    }

    private static decimal? Number(string value) =>
        value == "" ? null : decimal.Parse(value, CultureInfo.InvariantCulture);
}
