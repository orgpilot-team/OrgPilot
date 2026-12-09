using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

internal sealed record ThresholdPreviewRequest(Guid CommandId, string KpiId, string EntityId,
    string CurrentDefinitionId, decimal? Target, decimal? Warn);
internal sealed record ThresholdConfirmRequest(string CandidateId, bool Confirmed);
internal sealed record ThresholdPreview(string CandidateId, string KpiId, string EntityId,
    string CurrentDefinitionId, string DefinitionId, decimal? PreviousTarget, decimal? PreviousWarn,
    decimal? Target, decimal? Warn, decimal? Crit, int Direction, int EffectiveDay, string OrganizationVersion);

// Product-only application lifecycle. The exact current approved registration is the base;
// a historical snapshot, arbitrary eligible version or client-supplied receipt never grants authority.
// The product registration lifecycle must establish an approved initial KPI pointer.
internal sealed class ProductThresholdService(ConfigurationDbContext db, IConfigurationStore store,
    ConfigurationValidator validator, ConfigurationVersionReader versions,
    CurrentConfigurationAuthorization authorization, IKpiVersionCatalog catalog,
    PostgreSqlThresholdRegistry registry, IConfiguration configuration, TimeProvider time)
{
    internal async Task<ThresholdPreview> PreviewAsync(VerifiedLogin? login, ThresholdPreviewRequest request,
        CancellationToken cancellationToken)
    {
        var day = BusinessDay();
        var access = await RequireAccessAsync(login, day, cancellationToken);
        if (request.CommandId == Guid.Empty || !ValidIdentifier(request.KpiId) ||
            !ValidIdentifier(request.EntityId) || !IsFingerprint(request.CurrentDefinitionId))
        {
            throw new ArgumentException("Exact command, KPI, entity and base definition are required.");
        }

        RequireScope(access, request.EntityId);
        var active = await versions.ResolveAsync(day, cancellationToken);
        var current = RequireBase(active, request.KpiId);
        var (reference, proof) = ReadBase(current, request.EntityId);
        if (reference != request.CurrentDefinitionId)
        {
            throw new InvalidOperationException("Threshold base is stale.");
        }

        var proposed = await PrepareAsync(request.KpiId, reference, proof, request.Target, request.Warn,
            cancellationToken);
        var payload = new ProductThresholdChange(request.KpiId, proposed.DefinitionId, reference, proof,
            proposed.Target, proposed.Warn, access.OrganizationVersion, current.Id, EvidenceProjectionVersion.Current);
        var command = ProductThresholdChange.CommandPrefix + access.Actor.Id + ":" + request.CommandId.ToString("N");
        var service = CreateService(login, day, access, proof.EntityId, request.KpiId, command);
        // Registry writes occur only on confirmation. The proposal is already fully validated
        // by PrepareAsync and persisted as an immutable, inactive candidate.
        var candidate = await service.SubmitAsync(CandidateKind.KpiDefinition, request.KpiId, day,
            access.Actor.Id, command, payload, cancellationToken);
        return new(candidate.Id, request.KpiId, proof.EntityId, reference, proposed.DefinitionId,
            proposed.PreviousTarget, proposed.PreviousWarn, proposed.Target, proposed.Warn,
            proposed.Crit, proposed.Direction, candidate.EffectiveDay, access.OrganizationVersion);
    }

    internal async Task ConfirmAsync(VerifiedLogin? login, ThresholdConfirmRequest request,
        CancellationToken cancellationToken)
    {
        if (!request.Confirmed || !IsFingerprint(request.CandidateId))
        {
            throw new ArgumentException("Explicit confirmation of an exact proposal is required.");
        }

        var day = BusinessDay();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var access = await RequireAccessAsync(login, day, cancellationToken);
        var owned = await db.Candidates.AsNoTracking().AnyAsync(row => row.Id == request.CandidateId &&
            row.ActorId == access.Actor.Id && row.Kind == CandidateKind.KpiDefinition &&
            row.CommandId.StartsWith(ProductThresholdChange.CommandPrefix), cancellationToken);
        if (!owned)
        {
            throw new UnauthorizedAccessException("Threshold proposal is not accessible.");
        }

        var candidate = await store.ReadCandidateAsync(request.CandidateId, cancellationToken);
        var payload = JsonSerializer.Deserialize<ProductThresholdChange>(candidate.PayloadJson)
            ?? throw new InvalidDataException("Missing product threshold proposal.");
        RequireScope(access, payload.ThresholdProof.EntityId);
        var active = await versions.ResolveAsync(day, cancellationToken);
        var next = await versions.ResolveAsync(day + 1, cancellationToken);
        var current = RequireBase(active, candidate.Key);
        var (reference, proof) = ReadBase(current, payload.ThresholdProof.EntityId);
        var nextId = RequireBase(next, candidate.Key).Id;
        if (candidate.SubmittedDay != day || payload.KpiId != candidate.Key ||
            payload.PolicyVersion != EvidenceProjectionVersion.Current ||
            payload.OrganizationVersion != access.OrganizationVersion ||
            payload.BaseCandidateId != current.Id || payload.CurrentDefinitionId != reference ||
            proof != payload.ThresholdProof || (nextId != current.Id && nextId != candidate.Id) ||
            next.Candidates.SingleOrDefault(row => row.Kind == CandidateKind.Organization)?.Id !=
                access.OrganizationVersion)
        {
            throw new InvalidOperationException("Threshold proposal is stale.");
        }

        var proposed = await PrepareAsync(payload.KpiId, reference, proof, payload.Target, payload.Warn, cancellationToken);
        if (proposed.DefinitionId != payload.DefinitionVersion)
        {
            throw new InvalidOperationException("Threshold definition differs from the confirmed preview.");
        }

        var service = CreateService(login, day, access, proof.EntityId, payload.KpiId, candidate.CommandId);
        // Recheck authorization before registration, then recheck it and registry eligibility
        // again in ConfigurationService.ApproveAsync. A failed approval leaves only an
        // inactive, content-addressed registry definition, never an active version.
        await authorization.ThresholdAuthorityFor(login, day, access.OrganizationVersion, proof.EntityId,
            payload.KpiId, candidate.CommandId).DemandAsync(access.Actor.Id, candidate.Kind, candidate.Key, cancellationToken);
        if (proposed.DefinitionId != proof.CertifiedDefinitionId)
        {
            await registry.RegisterAsync(new(proof.CertifiedDefinitionId, proof.CertifiedReceiptId,
                payload.KpiId, proof.EntityId, payload.Target, payload.Warn), proposed.DefinitionId, cancellationToken);
        }

        await service.ApproveAsync(candidate.Id, access.Actor.Id, day, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<OperationalThresholdPreview> PrepareAsync(string kpiId, string currentId,
        OperationalThresholdProof proof, decimal? target, decimal? warn, CancellationToken cancellationToken)
    {
        var current = await catalog.FindOperationalEligibleAsync(currentId, proof, cancellationToken);
        var certified = await catalog.FindOperationalBaseAsync(proof.CertifiedDefinitionId,
            proof.CertifiedReceiptId, cancellationToken);
        if (current is null || certified is null || current.KpiId != kpiId || certified.KpiId != kpiId ||
            current.EntityId != proof.EntityId || certified.EntityId != proof.EntityId ||
            (current.Target == target && current.Warn == warn))
        {
            throw new InvalidDataException("Threshold proposal is empty or its exact base is not eligible.");
        }

        if (certified.Target == target && certified.Warn == warn)
        {
            // Returning to the original certified thresholds reuses its immutable version.
            return new(proof.CertifiedDefinitionId, proof.CertifiedReceiptId, proof.CertifiedDefinitionId,
                kpiId, proof.EntityId, current.Target, current.Warn, target, warn, certified.Crit, certified.Direction);
        }

        var proposed = await registry.PreviewAsync(new(proof.CertifiedDefinitionId, proof.CertifiedReceiptId,
            kpiId, proof.EntityId, target, warn), cancellationToken);
        return proposed with { PreviousTarget = current.Target, PreviousWarn = current.Warn };
    }

    private static ConfigurationCandidate RequireBase(ActiveConfiguration active, string kpiId) =>
        active.Candidates.SingleOrDefault(row => row.Kind == CandidateKind.KpiDefinition && row.Key == kpiId)
            ?? throw new InvalidOperationException("An approved current KPI registration is required.");

    internal static (string DefinitionId, OperationalThresholdProof Proof) ReadBase(ConfigurationCandidate current,
        string entityId, bool allowDisabled = false)
    {
        if (current.CommandId.StartsWith(ProductKpiAvailabilityChange.Prefix, StringComparison.Ordinal))
        {
            var availability = JsonSerializer.Deserialize<ProductKpiAvailabilityChange>(current.PayloadJson)
                ?? throw new InvalidDataException("Invalid current KPI availability.");
            if (availability.KpiId != current.Key || availability.ThresholdProof.EntityId != entityId)
                throw new InvalidDataException("Current KPI scope differs.");
            if (availability.Disabled && !allowDisabled)
                throw new InvalidOperationException("Disabled KPI must be explicitly re-enabled first.");
            return (availability.DefinitionVersion, availability.ThresholdProof);
        }

        if (current.CommandId.StartsWith(ProductManagedKpiChange.Prefix, StringComparison.Ordinal))
        {
            var managed = JsonSerializer.Deserialize<ProductManagedKpiChange>(current.PayloadJson)
                ?? throw new InvalidDataException("Invalid current managed KPI.");
            if (managed.KpiId != current.Key || managed.ThresholdProof.EntityId != entityId)
                throw new InvalidDataException("Current managed KPI scope differs.");
            return (managed.DefinitionVersion, managed.ThresholdProof);
        }
        if (current.CommandId.StartsWith(ProductThresholdChange.CommandPrefix, StringComparison.Ordinal))
        {
            var change = JsonSerializer.Deserialize<ProductThresholdChange>(current.PayloadJson)
                ?? throw new InvalidDataException("Invalid current threshold registration.");
            if (change.KpiId != current.Key || change.ThresholdProof.EntityId != entityId)
            {
                throw new InvalidDataException("Current KPI scope does not match the proposal.");
            }

            return (change.DefinitionVersion, change.ThresholdProof);
        }

        var registered = JsonSerializer.Deserialize<KpiChange>(current.PayloadJson)
            ?? throw new InvalidDataException("Invalid current KPI registration.");
        if (registered.KpiId != current.Key)
        {
            throw new InvalidDataException("Current KPI registration key mismatch.");
        }

        return (registered.DefinitionVersion, new(registered.DefinitionVersion, registered.ParityReceiptId, entityId));
    }

    private int BusinessDay()
    {
        var day = ProductBusinessCalendar.Resolve(configuration, time).Day;
        return day is > 0 and < int.MaxValue ? day.Value
            : throw new InvalidOperationException("Product business calendar is unavailable.");
    }

    private async Task<CurrentPriorityAccess> RequireAccessAsync(VerifiedLogin? login, int day,
        CancellationToken cancellationToken) =>
        await authorization.ResolvePriorityAsync(login, day, cancellationToken)
            ?? throw new UnauthorizedAccessException("Current manager identity is required.");

    private void RequireScope(CurrentPriorityAccess access, string scopeId)
    {
        if (!authorization.CanConfigureScope(access, scopeId))
        {
            throw new UnauthorizedAccessException("KPI is outside the manager's operational scope.");
        }
    }

    private ConfigurationService CreateService(VerifiedLogin? login, int day, CurrentPriorityAccess access,
        string scope, string key, string command) => new(store,
            authorization.ThresholdAuthorityFor(login, day, access.OrganizationVersion, scope, key, command), validator);

    private static bool IsFingerprint(string? value) => value is { Length: 64 } &&
        value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static bool ValidIdentifier(string? value) => value is { Length: >= 1 and <= 100 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');
}
