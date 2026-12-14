using System.Text.Json;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

internal sealed record VisualizationPreviewCommand(Guid CommandId, string KpiId, string EntityId,
    string DefinitionId, string? BaseVersion, string ChartType);
internal sealed record VisualizationPreviewView(string CandidateId, string KpiId, string DefinitionId,
    string ChartType, string? BaseVersion, int EffectiveDay, string OrganizationVersion);

internal sealed class ProductVisualizationService(IProductConfigurationPersistence persistence, IConfigurationStore store,
    ConfigurationValidator validator, IConfigurationVersionReader versions, CurrentConfigurationAuthorization authorization,
    ISharedVisualizationReader settings, IConfiguration configuration, TimeProvider time)
{
    internal async Task<SharedVisualizationSetting> ReadAsync(VerifiedLogin? login, string kpiId, string entityId,
        CancellationToken token)
    {
        var day = Day();
        var access = await authorization.RequireSeniorAsync(login, day, token);
        var (id, _) = await CurrentAsync(access, kpiId, entityId, day, token);
        return await settings.ReadAsync(kpiId, id, EvidenceProjectionVersion.Current, day, true, token);
    }

    internal async Task<VisualizationPreviewView> PreviewAsync(VerifiedLogin? login, VisualizationPreviewCommand request,
        CancellationToken token)
    {
        var day = Day();
        var access = await authorization.RequireSeniorAsync(login, day, token);
        if (request.CommandId == Guid.Empty || !SharedVisualizationChange.IsSupported(request.ChartType))
        {
            throw new ArgumentException("Only compatible line or daily-comparison bar settings are supported.");
        }
        var (definition, proof) = await CurrentAsync(access, request.KpiId, request.EntityId, day, token);
        var current = await settings.ReadAsync(request.KpiId, definition, EvidenceProjectionVersion.Current, day, true, token);
        if (request.DefinitionId != definition || request.BaseVersion != current.BaseVersion)
        {
            throw new InvalidOperationException("Shared visualization proposal is stale.");
        }
        var change = new SharedVisualizationChange(request.KpiId, definition, proof, request.ChartType,
            current.BaseVersion, access.OrganizationVersion, EvidenceProjectionVersion.Current);
        var command = SharedVisualizationChange.Prefix+access.Actor.Id+":"+request.CommandId.ToString("N");
        var candidate = await Service(login, day, access, request.KpiId, command).SubmitValidatedAsync(
            CandidateKind.SharedVisualization, request.KpiId, day, access.Actor.Id, command, change, token);
        return new(candidate.Id, request.KpiId, definition, request.ChartType, change.BaseVersion,
            candidate.EffectiveDay, access.OrganizationVersion);
    }

    internal async Task ConfirmAsync(VerifiedLogin? login, ManagementConfirmationCommand request, CancellationToken token)
    {
        if (!request.Confirmed || request.CandidateId is not {Length:64} id ||
            !id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
        {
            throw new ArgumentException("Explicit confirmation of the exact proposal is required.");
        }
        var day = Day();
        await using var tx = await persistence.BeginConfirmationAsync(token);
        var access = await authorization.RequireSeniorAsync(login, day, token);
        if (!await persistence.OwnsCandidateAsync(id, access.Actor.Id, CandidateKind.SharedVisualization,
            SharedVisualizationChange.Prefix, null, token))
        {
            throw new UnauthorizedAccessException("Shared visualization candidate is not accessible.");
        }
        var candidate = await store.ReadCandidateAsync(id, token);
        var change = JsonSerializer.Deserialize<SharedVisualizationChange>(candidate.PayloadJson)
            ?? throw new InvalidDataException("Missing shared visualization change.");
        var (definition, proof) = await CurrentAsync(access, candidate.Key, change.Proof.EntityId, day, token);
        var head = await settings.LatestAsync(candidate.Key, day, token);
        if (candidate.SubmittedDay != day || change.OrganizationVersion != access.OrganizationVersion ||
            definition != change.DefinitionId || proof != change.Proof ||
            (head?.Id != change.BaseVersion && head?.Id != id))
        {
            throw new InvalidOperationException("Shared visualization base changed.");
        }
        await Service(login, day, access, candidate.Key, candidate.CommandId).ApproveAsync(id, access.Actor.Id, day, token);
        await tx.CommitAsync(token);
    }

    private async Task<(string Id, OperationalThresholdProof Proof)> CurrentAsync(CurrentPriorityAccess access,
        string kpiId, string scope, int day, CancellationToken token)
    {
        if (!NativeKpiSql.ValidId(kpiId) || !kpiId.StartsWith("P_", StringComparison.Ordinal) || !NativeKpiSql.ValidId(scope))
        {
            throw new ArgumentException("An exact additional native KPI is required.");
        }
        if (!authorization.CanConfigureScope(access, scope))
        {
            throw new UnauthorizedAccessException("KPI scope is outside current configuration authority.");
        }
        var candidate = (await versions.ResolveAsync(day, token)).Candidates.SingleOrDefault(c =>
            c.Kind == CandidateKind.KpiDefinition && c.Key == kpiId)
            ?? throw new InvalidOperationException("Current KPI registration is required.");
        return ProductThresholdService.ReadBase(candidate, scope);
    }

    private ConfigurationService Service(VerifiedLogin? login, int day, CurrentPriorityAccess access, string key, string command) =>
        new(store, authorization.ManagementAuthorityFor(login, day, access.OrganizationVersion,
            CandidateKind.SharedVisualization, key, command), validator);
    private int Day() => ProductBusinessCalendar.Resolve(configuration, time).Day is int day && day>0 && day<int.MaxValue
        ?day:throw new InvalidOperationException("Product calendar unavailable.");
}
