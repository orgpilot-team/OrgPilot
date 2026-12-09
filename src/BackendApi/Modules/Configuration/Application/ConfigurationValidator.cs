using System.Text.Json;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

public sealed class ConfigurationValidator(IKpiVersionCatalog catalog)
{

    public async Task<string> ValidateAsync(ConfigurationCandidate candidate, CancellationToken cancellationToken)
    {
        switch (candidate.Kind)
        {
            case CandidateKind.KpiDefinition:
                {
                    if (candidate.CommandId.StartsWith(ProductKpiAvailabilityChange.Prefix, StringComparison.Ordinal))
                    {
                        var availability = Read<ProductKpiAvailabilityChange>(candidate.PayloadJson);
                        if (availability.KpiId != candidate.Key || !candidate.Key.StartsWith("P_", StringComparison.Ordinal) ||
                            availability.ThresholdProof is null || availability.PolicyVersion != EvidenceProjectionVersion.Current ||
                            availability.ThresholdProof.CertifiedReceiptId !=
                                PostgreSqlManagedKpiRegistry.NativeReceipt(availability.ThresholdProof.CertifiedDefinitionId) ||
                            await catalog.FindOperationalEligibleAsync(availability.DefinitionVersion,
                                availability.ThresholdProof, cancellationToken) is not { } availabilityVersion ||
                            availabilityVersion.KpiId != candidate.Key || availabilityVersion.EntityId != availability.ThresholdProof.EntityId)
                            throw new InvalidDataException("Only a valid additional native KPI can change availability.");
                        return ConfigurationFingerprint.Of(new { candidate.Id, Validator = "product-availability-v1",
                            availability.ThresholdProof, availability.Disabled });
                    }

                    if (candidate.CommandId.StartsWith(ProductManagedKpiChange.Prefix, StringComparison.Ordinal))
                    {
                        var managed = Read<ProductManagedKpiChange>(candidate.PayloadJson);
                        var eligible = await catalog.FindOperationalEligibleAsync(managed.DefinitionVersion,
                            managed.ThresholdProof, cancellationToken);
                        if (managed.KpiId != candidate.Key || managed.Draft.KpiId != candidate.Key ||
                            managed.PolicyVersion != EvidenceProjectionVersion.Current ||
                            eligible is null || eligible.KpiId != candidate.Key ||
                            eligible.EntityId != managed.Draft.EntityId || eligible.Target != managed.Draft.Target ||
                            eligible.Warn != managed.Draft.Warn || eligible.Crit != managed.Draft.Crit ||
                            eligible.Direction != managed.Draft.Direction ||
                            eligible.EscalateAfterDays != managed.Draft.EscalateAfterDays)
                            throw new InvalidDataException("Managed KPI validation evidence is missing or inconsistent.");
                        return ConfigurationFingerprint.Of(new { candidate.Id, Validator = "product-management-v1", managed.ThresholdProof });
                    }

                    if (candidate.CommandId.StartsWith(ProductThresholdChange.CommandPrefix, StringComparison.Ordinal))
                    {
                        var operational = Read<ProductThresholdChange>(candidate.PayloadJson);
                        if (operational.KpiId != candidate.Key || operational.ThresholdProof is null ||
                            operational.CurrentDefinitionId == operational.DefinitionVersion ||
                            operational.PolicyVersion != EvidenceProjectionVersion.Current)
                        {
                            throw new InvalidDataException("Invalid product threshold candidate.");
                        }

                        var before = await catalog.FindOperationalEligibleAsync(operational.CurrentDefinitionId,
                            operational.ThresholdProof, cancellationToken);
                        var after = await catalog.FindOperationalEligibleAsync(operational.DefinitionVersion,
                            operational.ThresholdProof, cancellationToken);
                        if (before is null || after is null || before.KpiId != candidate.Key ||
                            after.KpiId != candidate.Key || after.Target != operational.Target ||
                            after.Warn != operational.Warn || (before.Target == after.Target && before.Warn == after.Warn))
                        {
                            throw new InvalidDataException("Operational threshold registration is not eligible.");
                        }

                        return ConfigurationFingerprint.Of(new
                        {
                            candidate.Id,
                            Validator = "operational-threshold-v1",
                            operational.ThresholdProof
                        });
                    }

                    var change = Read<KpiChange>(candidate.PayloadJson);
                    if (change.KpiId != candidate.Key)
                    {
                        throw new InvalidDataException("Candidate key differs from KPI ID.");
                    }

                    var version = await catalog.FindEligibleAsync(change.DefinitionVersion, change.ParityReceiptId,
                    cancellationToken);
                    if (version is null || version.KpiId != change.KpiId)
                    {
                        throw new InvalidDataException("KPI version is not eligible.");
                    }

                    var (direction, warn, crit, target) = (version.Direction, version.Warn, version.Crit, version.Target);
                    if (direction is not (1 or -1) || version.EscalateAfterDays < 0 ||
                        (warn is null) != (crit is null) ||
                        (warn is { } w && crit is { } c && direction * (w - c) < 0) ||
                        (target is { } t && warn is { } warning && direction * (t - warning) < 0))
                    {
                        throw new InvalidDataException("Thresholds contradict KPI direction.");
                    }

                    return change.ParityReceiptId;
                }
            case CandidateKind.SharedVisualization:
                {
                    var setting = Read<SharedVisualizationChange>(candidate.PayloadJson);
                    if (!candidate.CommandId.StartsWith(SharedVisualizationChange.Prefix,StringComparison.Ordinal) ||
                        candidate.EffectiveDay != candidate.SubmittedDay || setting.KpiId != candidate.Key ||
                        !setting.KpiId.StartsWith("P_",StringComparison.Ordinal) ||
                        setting.PolicyVersion != EvidenceProjectionVersion.Current ||
                        !SharedVisualizationChange.IsSupported(setting.ChartType) ||
                        setting.Proof is null ||
                        setting.Proof.CertifiedReceiptId != PostgreSqlManagedKpiRegistry.NativeReceipt(setting.Proof.CertifiedDefinitionId) ||
                        await catalog.FindOperationalEligibleAsync(setting.DefinitionId,setting.Proof,cancellationToken)
                            is not { } presentationVersion ||
                        presentationVersion.KpiId != setting.KpiId || presentationVersion.EntityId != setting.Proof.EntityId)
                        throw new InvalidDataException("Shared visualization requires a compatible registered native KPI.");
                    return ConfigurationFingerprint.Of(new { candidate.Id, Validator = "shared-visualization-v1" });
                }
            case CandidateKind.Organization:
                if (candidate.Key != "ORG")
                {
                    throw new InvalidDataException("Organization revision must use ORG key.");
                }

                ValidateOrganization(Read<OrganizationRevision>(candidate.PayloadJson));
                break;
            case CandidateKind.ManagerPriority:
                {
                    var priority = Read<ManagerPriority>(candidate.PayloadJson);
                    if (priority.ManagerId != candidate.Key || priority.OrderedKpiIds.Count == 0 ||
                        priority.OrderedKpiIds.Any(string.IsNullOrWhiteSpace) ||
                        priority.OrderedKpiIds.Distinct(StringComparer.Ordinal).Count() != priority.OrderedKpiIds.Count)
                    {
                        throw new InvalidDataException("Invalid manager priority.");
                    }

                    if (!await catalog.ContainsAllAsync(priority.OrderedKpiIds.ToArray(), cancellationToken))
                    {
                        throw new InvalidDataException("Unknown manager priority KPI.");
                    }

                    break;
                }
            default:
                throw new InvalidDataException("Unknown candidate kind.");
        }
        return ConfigurationFingerprint.Of(new
        {
            candidate.Id,
            Validator = "configuration-v1"
        });
    }

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json)
        ?? throw new InvalidDataException("Missing candidate payload.");

    private static void ValidateOrganization(OrganizationRevision revision)
    {
        var units = revision.Units.ToDictionary(u => u.Id, StringComparer.Ordinal);
        var teams = revision.Teams.ToDictionary(t => t.Id, StringComparer.Ordinal);
        var managers = revision.Managers.ToDictionary(m => m.Id, StringComparer.Ordinal);
        var staff = revision.Staff.ToDictionary(s => s.Id, StringComparer.Ordinal);
        if (!units.TryGetValue("ORG", out var root) || root.ParentId is not null ||
            units.Keys.Intersect(teams.Keys, StringComparer.Ordinal).Any() ||
            units.Keys.Concat(teams.Keys).Concat(managers.Keys).Concat(staff.Keys).Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidDataException("Invalid organization root or identifiers.");
        }

        foreach (var unit in units.Values)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var current = unit;
            while (current.ParentId is { } parent)
            {
                if (!seen.Add(current.Id) || !units.TryGetValue(parent, out var next))
                {
                    throw new InvalidDataException("Invalid unit hierarchy.");
                }

                current = next;
            }
            if (current.Id != "ORG" || !managers.TryGetValue(unit.ManagerId, out var manager) || manager.ScopeId != unit.Id)
            {
                throw new InvalidDataException("Invalid unit manager.");
            }
        }
        foreach (var team in teams.Values)
        {
            if (!units.ContainsKey(team.UnitId) || !managers.TryGetValue(team.ManagerId, out var manager) ||
                manager.ScopeId != team.Id)
            {
                throw new InvalidDataException("Invalid team or supervisor.");
            }
        }

        foreach (var member in staff.Values)
        {
            if (!teams.ContainsKey(member.TeamId))
            {
                throw new InvalidDataException("Invalid staff team.");
            }
        }

        if (!OrganizationHierarchy.HasValidLevels(revision))
            throw new InvalidDataException("Invalid organization level definitions or assignments.");

        foreach (var manager in managers.Values)
        {
            if (!units.ContainsKey(manager.ScopeId) && !teams.ContainsKey(manager.ScopeId))
            {
                throw new InvalidDataException("Invalid manager scope.");
            }
        }
    }
}
