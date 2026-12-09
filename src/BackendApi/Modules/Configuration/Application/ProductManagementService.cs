using System.Text.Json;
using System.Text.Json.Serialization;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

internal sealed record OrganizationPreviewCommand(Guid CommandId, string BaseVersion, OrganizationUnit[] Units,
    OrganizationTeam[] Teams, OrganizationManager[] Managers, OrganizationStaff[] Staff);
internal sealed record OrganizationPreviewView(string CandidateId, string BaseVersion, int EffectiveDay,
    OrganizationUnit[] Units, OrganizationTeam[] Teams, OrganizationManager[] Managers, OrganizationStaff[] Staff);
internal sealed record ManagedKpiPreviewCommand(Guid CommandId, string KpiId, string EntityId,
    string? CurrentDefinitionId, string? CertifiedDefinitionId, string? CertifiedReceiptId,
    string Name, string Unit, string Sql, int Direction,
    [property: JsonRequired] string? Target, [property: JsonRequired] string? Warn,
    [property: JsonRequired] string? Crit, int EscalateAfterDays, int Precision);
internal sealed record ManagedKpiPreviewView(string CandidateId, string KpiId, string EntityId,
    string DefinitionId, string? CurrentDefinitionId, string Sql, string Name, string Unit,
    int Direction, string? Target, string? Warn, string? Crit, int EscalateAfterDays, int Precision,
    string ValidationMode, int EffectiveDay, string OrganizationVersion);
internal sealed record ManagementConfirmationCommand(string CandidateId, bool Confirmed);
internal sealed record KpiAvailabilityCommand(Guid CommandId, string KpiId, string EntityId,
    string CurrentDefinitionId, bool Disabled);
internal sealed record KpiAvailabilityPreview(string CandidateId, string KpiId, string EntityId,
    string DefinitionId, bool Disabled, int EffectiveDay, string OrganizationVersion);

internal sealed class ProductManagementService(IProductConfigurationPersistence persistence, IConfigurationStore store,
    ConfigurationValidator validator, IConfigurationVersionReader versions,
    CurrentConfigurationAuthorization authorization, IKpiVersionCatalog catalog,
    IManagedKpiRegistry registry, IConfiguration configuration, TimeProvider time)
{
    internal async Task<OrganizationPreviewView> PreviewOrganizationAsync(VerifiedLogin? login,
        OrganizationPreviewCommand request, CancellationToken token)
    {
        var day = Day();
        var access = await authorization.RequireSeniorAsync(login, day, token);
        if (request.CommandId == Guid.Empty || request.BaseVersion != access.OrganizationVersion)
        {
            throw new InvalidOperationException("Organization proposal is stale or lacks command identity.");
        }
        if (request.Units is not { Length: >= 1 and <= 1000 } || request.Teams is not { Length: <= 5000 } ||
            request.Managers is not { Length: <= 6000 } || request.Staff is not { Length: <= 20000 } ||
            request.Units.Any(u => u is null || !NativeKpiSql.ValidId(u.Id) || !NativeKpiSql.ValidId(u.ManagerId)) ||
            request.Teams.Any(t => t is null || !NativeKpiSql.ValidId(t.Id) || !NativeKpiSql.ValidId(t.ManagerId)) ||
            request.Managers.Any(m => m is null || !NativeKpiSql.ValidId(m.Id) || !NativeKpiSql.ValidId(m.ScopeId)) ||
            request.Staff.Any(s => s is null || !NativeKpiSql.ValidId(s.Id) || !NativeKpiSql.ValidId(s.TeamId)))
        {
            throw new ArgumentException("Invalid bounded organization draft.");
        }

        var change = new ProductOrganizationChange(request.Units.OrderBy(u => u.Id, StringComparer.Ordinal).ToArray(),
            request.Teams.OrderBy(t => t.Id, StringComparer.Ordinal).ToArray(),
            request.Managers.OrderBy(m => m.Id, StringComparer.Ordinal).ToArray(),
            request.Staff.OrderBy(s => s.Id, StringComparer.Ordinal).ToArray(),
            OrganizationHierarchy.Levels(access.Organization), access.OrganizationVersion, EvidenceProjectionVersion.Current);
        await ValidateOrganizationAsync(change, day, token);
        var command = ProductOrganizationChange.Prefix + access.Actor.Id + ":" + request.CommandId.ToString("N");
        var candidate = await Service(login, day, access, CandidateKind.Organization, "ORG", command)
            .SubmitValidatedAsync(CandidateKind.Organization, "ORG", day, access.Actor.Id, command, change, token);
        return new(candidate.Id, change.BaseVersion, candidate.EffectiveDay, change.Units.ToArray(),
            change.Teams.ToArray(), change.Managers.ToArray(), change.Staff.ToArray());
    }

    internal async Task<ManagedKpiPreviewView> PreviewKpiAsync(VerifiedLogin? login,
        ManagedKpiPreviewCommand request, CancellationToken token)
    {
        var day = Day();
        var access = await authorization.RequireSeniorAsync(login, day, token);
        if (request.CommandId == Guid.Empty || !NativeKpiSql.ValidId(request.KpiId) ||
            !NativeKpiSql.ValidId(request.EntityId))
        {
            throw new ArgumentException("Invalid KPI command.");
        }

        var draft = new ManagedKpiDraft(request.KpiId, request.EntityId, request.Name, request.Unit, request.Sql,
            request.Direction, ProductThresholdEndpoints.Parse(request.Target), ProductThresholdEndpoints.Parse(request.Warn),
            ProductThresholdEndpoints.Parse(request.Crit), request.EscalateAfterDays, request.Precision);
        var active = await versions.ResolveAsync(day, token);
        var current = Current(active, CandidateKind.KpiDefinition, draft.KpiId);
        string? registryBase = null, receipt = null;
        if (current is not null)
        {
            var reference = ConfigurationVersionReader.References(active).KpiVersions.Single(v => v.KpiId == draft.KpiId);
            var oldScope = (await catalog.FindPinnedAsync(reference, token))?.EntityId
                ?? throw new InvalidDataException("Current KPI scope is unavailable.");
            if (!authorization.CanConfigureScope(access, oldScope))
            {
                throw new UnauthorizedAccessException("Current KPI scope is outside management authority.");
            }
            var (id, proof) = ProductThresholdService.ReadBase(current, oldScope);
            if (request.CurrentDefinitionId != id || request.CertifiedDefinitionId is not null || request.CertifiedReceiptId is not null)
            {
                throw new InvalidOperationException("KPI proposal has a stale or inconsistent base.");
            }
            registryBase = id;
            receipt = await registry.ResolveManagementReceiptAsync(id, proof, token);
        }
        else
        {
            if (request.CurrentDefinitionId is not null ||
                (request.CertifiedDefinitionId is null) != (request.CertifiedReceiptId is null))
            {
                throw new InvalidOperationException("KPI proposal has an invalid initial base.");
            }
            registryBase = request.CertifiedDefinitionId;
            receipt = request.CertifiedReceiptId;
            if (registryBase is not null && await catalog.FindEligibleAsync(registryBase, receipt, token) is null)
            {
                throw new InvalidDataException("Initial certified registration requires an exact passing receipt.");
            }
        }

        if (!authorization.CanConfigureScope(access, draft.EntityId))
        {
            throw new UnauthorizedAccessException("Proposed KPI scope is outside management authority.");
        }
        var owner = Owner(access, draft.EntityId, registryBase is null || draft.KpiId.StartsWith("P_", StringComparison.Ordinal));
        var preview = await registry.PreviewAsync(draft, owner, registryBase, receipt, token);
        if (current is not null && preview.Definition.Id == request.CurrentDefinitionId)
        {
            throw new InvalidOperationException("KPI proposal does not change the active definition.");
        }

        // Canonicalize equivalent decimals and SQL whitespace to the exact preview.
        draft = draft with { Target = preview.Definition.Target, Warn = preview.Definition.Warn,
            Crit = preview.Definition.Crit, Sql = preview.Definition.PostgreSql };
        var payload = new ProductManagedKpiChange(draft.KpiId, preview.Definition.Id, preview.Proof, draft, current?.Id,
            request.CurrentDefinitionId, registryBase, receipt, access.OrganizationVersion, EvidenceProjectionVersion.Current);
        var command = ProductManagedKpiChange.Prefix + access.Actor.Id + ":" + request.CommandId.ToString("N");
        var candidate = await Service(login, day, access, CandidateKind.KpiDefinition, draft.KpiId, command)
            .SubmitAsync(CandidateKind.KpiDefinition, draft.KpiId, day, access.Actor.Id, command, payload, token);
        var d = preview.Definition;
        return new(candidate.Id, d.KpiId, d.EntityId, d.Id, request.CurrentDefinitionId, d.PostgreSql, d.Name, d.Unit,
            d.Direction, ProductThresholdEndpoints.Format(d.Target), ProductThresholdEndpoints.Format(d.Warn),
            ProductThresholdEndpoints.Format(d.Crit), d.EscalateAfterDays, d.Precision ?? 0, preview.ValidationMode,
            candidate.EffectiveDay, access.OrganizationVersion);
    }

    internal async Task<KpiAvailabilityPreview> PreviewAvailabilityAsync(VerifiedLogin? login,
        KpiAvailabilityCommand request, CancellationToken token)
    {
        var day = Day();
        var access = await authorization.RequireSeniorAsync(login, day, token);
        if (request.CommandId == Guid.Empty || !NativeKpiSql.ValidId(request.KpiId) ||
            !NativeKpiSql.ValidId(request.EntityId))
        {
            throw new ArgumentException("An exact registered KPI and scope are required.");
        }
        var active = await versions.ResolveAsync(day, token);
        var current = Current(active, CandidateKind.KpiDefinition, request.KpiId)
            ?? throw new InvalidOperationException("KPI is not registered.");
        var (id, proof) = ProductThresholdService.ReadBase(current, request.EntityId, allowDisabled: true);
        var reference = ConfigurationVersionReader.References(active).KpiVersions.Single(v => v.KpiId == request.KpiId);
        if (id != request.CurrentDefinitionId || reference.Disabled == request.Disabled ||
            await catalog.FindOperationalEligibleAsync(id, proof, token) is not { } eligible ||
            eligible.KpiId != request.KpiId ||
            !authorization.CanConfigureScope(access, proof.EntityId))
        {
            throw new InvalidOperationException("KPI availability proposal is stale or ineligible.");
        }
        var command = ProductKpiAvailabilityChange.Prefix + access.Actor.Id + ":" + request.CommandId.ToString("N");
        var scheduled = Current(await versions.ResolveAsync(day + 1, token), CandidateKind.KpiDefinition, request.KpiId);
        if (scheduled?.Id != current.Id && scheduled?.CommandId != command)
        {
            throw new InvalidOperationException("Another KPI revision is already scheduled.");
        }
        var change = new ProductKpiAvailabilityChange(request.KpiId, id, proof, request.Disabled, current.Id,
            access.OrganizationVersion, EvidenceProjectionVersion.Current);
        var candidate = await Service(login, day, access, CandidateKind.KpiDefinition, request.KpiId, command)
            .SubmitValidatedAsync(CandidateKind.KpiDefinition, request.KpiId, day, access.Actor.Id, command, change, token);
        return new(candidate.Id, request.KpiId, request.EntityId, id, request.Disabled, candidate.EffectiveDay,
            access.OrganizationVersion);
    }

    internal async Task ConfirmAvailabilityAsync(VerifiedLogin? login, ManagementConfirmationCommand request,
        CancellationToken token)
    {
        if (!request.Confirmed || request.CandidateId is not { Length: 64 } id ||
            !id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
        {
            throw new ArgumentException("Explicit confirmation of an exact availability candidate required.");
        }
        var day = Day();
        await using var tx = await persistence.BeginConfirmationAsync(token);
        var access = await authorization.RequireSeniorAsync(login, day, token);
        if (!await persistence.OwnsCandidateAsync(id, access.Actor.Id, CandidateKind.KpiDefinition,
            ProductKpiAvailabilityChange.Prefix, null, token))
        {
            throw new UnauthorizedAccessException("Availability proposal is not accessible.");
        }
        var candidate = await store.ReadCandidateAsync(id, token);
        var change = JsonSerializer.Deserialize<ProductKpiAvailabilityChange>(candidate.PayloadJson)
            ?? throw new InvalidDataException("Missing availability proposal.");
        var active = await versions.ResolveAsync(day, token);
        var next = await versions.ResolveAsync(day + 1, token);
        var current = Current(active, candidate.Kind, candidate.Key)
            ?? throw new InvalidOperationException("KPI is not registered.");
        var scheduled = Current(next, candidate.Kind, candidate.Key);
        var (definition, proof) = ProductThresholdService.ReadBase(current, change.ThresholdProof.EntityId, allowDisabled: true);
        var reference = ConfigurationVersionReader.References(active).KpiVersions.Single(v => v.KpiId == candidate.Key);
        if (candidate.SubmittedDay != day || change.BaseCandidateId != current.Id ||
            change.OrganizationVersion != access.OrganizationVersion || change.PolicyVersion != EvidenceProjectionVersion.Current ||
            Current(next, CandidateKind.Organization, "ORG")?.Id != access.OrganizationVersion ||
            (scheduled?.Id != current.Id && scheduled?.Id != id) ||
            definition != change.DefinitionVersion || proof != change.ThresholdProof ||
            reference.Disabled == change.Disabled || !authorization.CanConfigureScope(access, proof.EntityId))
        {
            throw new InvalidOperationException("Availability proposal is stale or conflicts with a scheduled revision.");
        }
        await Service(login, day, access, candidate.Kind, candidate.Key, candidate.CommandId)
            .ApproveAsync(id, access.Actor.Id, day, token);
        await tx.CommitAsync(token);
    }

    internal async Task ConfirmAsync(VerifiedLogin? login, ManagementConfirmationCommand request,
        CandidateKind kind, CancellationToken token)
    {
        if (!request.Confirmed || request.CandidateId is not { Length: 64 } id ||
            !id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
        {
            throw new ArgumentException("Explicit confirmation of an exact candidate required.");
        }

        var day = Day();
        await using var tx = await persistence.BeginConfirmationAsync(token);
        var access = await authorization.RequireSeniorAsync(login, day, token);
        var prefix = kind == CandidateKind.Organization ? ProductOrganizationChange.Prefix : ProductManagedKpiChange.Prefix;
        if (!await persistence.OwnsCandidateAsync(id, access.Actor.Id, kind, prefix, null, token))
        {
            throw new UnauthorizedAccessException("Management proposal is not accessible.");
        }

        var candidate = await store.ReadCandidateAsync(id, token);
        var active = await versions.ResolveAsync(day, token);
        var next = await versions.ResolveAsync(day + 1, token);
        var current = Current(active, kind, candidate.Key);
        var scheduled = Current(next, kind, candidate.Key);
        if (candidate.SubmittedDay != day || (scheduled?.Id != current?.Id && scheduled?.Id != id))
        {
            throw new InvalidOperationException("Management proposal is stale or conflicts with a scheduled revision.");
        }

        var service = Service(login, day, access, kind, candidate.Key, candidate.CommandId);
        if (kind == CandidateKind.Organization)
        {
            var change = JsonSerializer.Deserialize<ProductOrganizationChange>(candidate.PayloadJson)
                ?? throw new InvalidDataException("Missing organization proposal.");
            if (change.BaseVersion != access.OrganizationVersion || change.PolicyVersion != EvidenceProjectionVersion.Current ||
                !active.Candidates.Where(c => c.Kind != CandidateKind.Organization).Select(c => c.Id).Order().SequenceEqual(
                    next.Candidates.Where(c => c.Kind != CandidateKind.Organization).Select(c => c.Id).Order()))
            {
                throw new InvalidOperationException("Organization base changed or another configuration is scheduled.");
            }
            await ValidateOrganizationAsync(change, day, token);
        }
        else
        {
            var change = JsonSerializer.Deserialize<ProductManagedKpiChange>(candidate.PayloadJson)
                ?? throw new InvalidDataException("Missing managed KPI proposal.");
            if (change.BaseCandidateId != current?.Id || change.OrganizationVersion != access.OrganizationVersion ||
                change.PolicyVersion != EvidenceProjectionVersion.Current ||
                Current(next, CandidateKind.Organization, "ORG")?.Id != access.OrganizationVersion)
            {
                throw new InvalidOperationException("Managed KPI base or organization changed.");
            }

            if (current is not null)
            {
                var reference = ConfigurationVersionReader.References(active).KpiVersions.Single(v => v.KpiId == change.KpiId);
                var oldScope = (await catalog.FindPinnedAsync(reference, token))?.EntityId
                    ?? throw new InvalidDataException("Current KPI scope is unavailable.");
                if (!authorization.CanConfigureScope(access, oldScope))
                {
                    throw new UnauthorizedAccessException("Current KPI scope is outside management authority.");
                }
                var (baseId, proof) = ProductThresholdService.ReadBase(current, oldScope);
                if (baseId != change.CurrentDefinitionId || baseId != change.RegistryBaseId ||
                    await registry.ResolveManagementReceiptAsync(baseId, proof, token) != change.RegistryBaseReceipt)
                {
                    throw new InvalidOperationException("Current KPI registration changed.");
                }
            }
            if (!authorization.CanConfigureScope(access, change.Draft.EntityId))
            {
                throw new UnauthorizedAccessException("Proposed KPI scope is outside management authority.");
            }
            var owner = Owner(access, change.Draft.EntityId, change.RegistryBaseId is null ||
                change.KpiId.StartsWith("P_", StringComparison.Ordinal));
            var preview = await registry.PreviewAsync(change.Draft, owner, change.RegistryBaseId, change.RegistryBaseReceipt, token);
            if (preview.Definition.Id != change.DefinitionVersion || preview.Proof != change.ThresholdProof)
            {
                throw new InvalidOperationException("Management preview changed.");
            }
            await authorization.ManagementAuthorityFor(login, day, access.OrganizationVersion, kind, candidate.Key,
                candidate.CommandId).DemandAsync(access.Actor.Id, kind, candidate.Key, token);
            await registry.RegisterAsync(preview, token);
        }
        await service.ApproveAsync(id, access.Actor.Id, day, token);
        await tx.CommitAsync(token);
    }

    private async Task ValidateOrganizationAsync(ProductOrganizationChange change, int day, CancellationToken token)
    {
        var revision = change.Revision();
        var scopes = OrganizationHierarchy.Nodes(revision).Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var kpi in ConfigurationVersionReader.References(await versions.ResolveAsync(day, token)).KpiVersions)
        {
            var eligible = await catalog.FindPinnedAsync(kpi, token);
            if (eligible is null || eligible.EntityId is null || !scopes.Contains(eligible.EntityId))
            {
                throw new InvalidOperationException("Organization revision removes a registered KPI scope.");
            }
        }

        if (revision.Units.Any(u => u.LevelId is not null && !change.LevelDefinitions.Any(l => l.Id == u.LevelId)) ||
            revision.Teams.Any(t => t.LevelId is not null && !change.LevelDefinitions.Any(l => l.Id == t.LevelId)))
        {
            throw new InvalidDataException("Unknown organization level.");
        }
    }

    private static string Owner(CurrentPriorityAccess access, string entityId, bool native)
    {
        var manager = access.Organization.Units.SingleOrDefault(u => u.Id == entityId)?.ManagerId ??
            access.Organization.Teams.SingleOrDefault(t => t.Id == entityId)?.ManagerId;
        if (manager is null || (native && entityId != "ORG" && !access.Organization.Teams.Any(t => t.Id == entityId)))
        {
            throw new UnauthorizedAccessException("KPI scope is unavailable for this SQL policy.");
        }
        return manager;
    }

    private int Day() => ProductBusinessCalendar.Resolve(configuration, time).Day is int day && day > 0 && day < int.MaxValue
        ? day : throw new InvalidOperationException("Product calendar unavailable.");

    private static ConfigurationCandidate? Current(ActiveConfiguration active, CandidateKind kind, string key) =>
        active.Candidates.SingleOrDefault(c => c.Kind == kind && c.Key == key);

    private ConfigurationService Service(VerifiedLogin? login, int day, CurrentPriorityAccess access, CandidateKind kind,
        string key, string command) => new(store, authorization.ManagementAuthorityFor(login, day, access.OrganizationVersion,
            kind, key, command), validator);
}
