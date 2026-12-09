using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

internal sealed record ManagementOrganizationView(string OrganizationVersion, int BusinessDay,
    OrganizationUnit[] Units, OrganizationTeam[] Teams, OrganizationManager[] Managers,
    OrganizationStaff[] Staff, OrganizationLevelDefinition[] LevelDefinitions);
internal sealed record ManagementKpiItem(string KpiId, string DefinitionId, string? EntityId,
    string? Name, string? Unit, string? Sql, string? Owner, int? Direction, string? Target,
    string? Warn, string? Crit, int? EscalateAfterDays, int? Precision, string? CertifiedReceiptId,
    bool Disabled, string Status);
internal sealed record ManagementKpiPage(string ConfigurationVersion, string OrganizationVersion,
    int BusinessDay, string Mode, ManagementKpiItem[] Items, string? NextCursor);

// The management exception to SQL visibility is senior-only. The query uses
// existing restricted registry views, never unregistered raw definitions or facts.
// Ordinary analytical endpoints and other managers receive no additional access.
internal sealed class ProductManagementReadService(ConfigurationDbContext db,
    ConfigurationVersionReader versions, CurrentConfigurationAuthorization authorization,
    IKpiVersionCatalog catalog, PostgreSqlManagedKpiRegistry registry, NpgsqlDataSource source,
    AuditService audit, IConfiguration configuration, TimeProvider time)
{
    internal async Task<ManagementOrganizationView> OrganizationAsync(VerifiedLogin? login,
        CancellationToken token)
    {
        var day = Day();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var access = await authorization.RequireSeniorAsync(login, day, token);
        var org = access.Organization;
        var response = new ManagementOrganizationView(access.OrganizationVersion, day,
            org.Units.OrderBy(u => u.Id, StringComparer.Ordinal).ToArray(),
            org.Teams.OrderBy(t => t.Id, StringComparer.Ordinal).ToArray(),
            org.Managers.OrderBy(m => m.Id, StringComparer.Ordinal).ToArray(),
            org.Staff.OrderBy(s => s.Id, StringComparer.Ordinal).ToArray(),
            OrganizationHierarchy.Levels(org).OrderBy(l => l.Order).ToArray());
        await RecordAsync(access, "management-organization", response, token);
        await tx.CommitAsync(token);
        return response;
    }

    internal async Task<ManagementKpiPage> CatalogAsync(VerifiedLogin? login, string mode,
        string? after, int? limit, string? expectedVersion, CancellationToken token)
    {
        var day = Day();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var access = await authorization.RequireSeniorAsync(login, day, token);
        var max = Math.Clamp(configuration.GetValue("Management:MaxCatalogPageSize", 100), 1, 100);
        var size = limit ?? Math.Min(25, max);
        if (mode is not ("active" or "certified") || size < 1 || size > max ||
            (after is not null && (after.Length is < 1 or > 100 || after.Any(char.IsControl))) ||
            (after is not null && expectedVersion is null))
            throw new ArgumentException("Invalid management catalog page.");
        var active = await versions.ResolveAsync(day, token);
        if (expectedVersion is not null && expectedVersion != active.Version)
            throw new InvalidOperationException("Management configuration changed; restart paging.");
        var references = ConfigurationVersionReader.References(active).KpiVersions;
        var items = new List<ManagementKpiItem>();
        string? nextCursor = null;
        if (mode == "active")
        {
            var page = references.Where(v => after is null || StringComparer.Ordinal.Compare(v.KpiId, after) > 0)
                .OrderBy(v => v.KpiId, StringComparer.Ordinal).Take(size + 1).ToArray();
            if (page.Length > size) nextCursor = page[size - 1].KpiId;
            foreach (var reference in page.Take(size))
            {
                var eligible = await catalog.FindPinnedAsync(reference, token);
                if (eligible?.EntityId is not { } scope)
                {
                    items.Add(Unavailable(reference.KpiId, reference.DefinitionId, null, reference.Disabled));
                    continue;
                }
                if (!authorization.CanConfigureScope(access, scope))
                    throw new UnauthorizedAccessException("Registered KPI scope is not available for management.");
                var candidate = active.Candidates.Single(c => c.Kind == CandidateKind.KpiDefinition && c.Key == reference.KpiId);
                try
                {
                    var (_, proof) = ProductThresholdService.ReadBase(candidate, scope, allowDisabled: true);
                    var receipt = await registry.ResolveManagementReceiptAsync(reference.DefinitionId, proof, token);
                    var definition = await registry.ReadAsync(reference.DefinitionId, receipt, token);
                    items.Add(definition is null ? Unavailable(reference.KpiId, reference.DefinitionId, scope, reference.Disabled)
                        : Item(definition, null, reference.Disabled, "registered"));
                }
                catch (InvalidDataException)
                {
                    // Invalid registry metadata is not returned as editable SQL.
                    items.Add(Unavailable(reference.KpiId, reference.DefinitionId, scope, reference.Disabled));
                }
            }
        }
        else
        {
            // A certified but not yet product-registered definition is an explicit
            // registration option, not an active KPI. Select a stable receipt per definition;
            // recheck its hash and canonical identity before returning it.
            var scopes = OrganizationHierarchy.Nodes(access.Organization).Select(n => n.Id)
                .Where(id => authorization.CanConfigureScope(access, id)).ToArray();
            var rows = new List<(string DefinitionId, string KpiId, string Scope, string Receipt)>();
            await using (var command = source.CreateCommand("""
                SELECT e."DefinitionId", e."KpiId", s."EntityId", min(e."ReceiptId")
                FROM kpi.eligible_versions e JOIN kpi.eligible_version_scopes s USING ("DefinitionId")
                WHERE s."EntityId"=ANY(@scopes) AND NOT (e."KpiId"=ANY(@registered))
                    AND (@after IS NULL OR e."DefinitionId" COLLATE "C" > @after COLLATE "C")
                GROUP BY e."DefinitionId",e."KpiId",s."EntityId"
                ORDER BY e."DefinitionId" COLLATE "C" LIMIT @limit
                """))
            {
                command.Parameters.AddWithValue("scopes", scopes);
                command.Parameters.AddWithValue("registered", references.Select(v => v.KpiId).ToArray());
                command.Parameters.AddWithValue("after", NpgsqlDbType.Text, (object?)after ?? DBNull.Value);
                command.Parameters.AddWithValue("limit", size + 1);
                await using var result = await command.ExecuteReaderAsync(token);
                while (await result.ReadAsync(token))
                    rows.Add((result.GetString(0),result.GetString(1),result.GetString(2),result.GetString(3)));
            }
            if (rows.Count > size) nextCursor = rows[size - 1].DefinitionId;
            foreach (var row in rows.Take(size))
            {
                try
                {
                    var eligible = await catalog.FindEligibleAsync(row.DefinitionId, row.Receipt, token);
                    var definition = eligible?.EntityId == row.Scope
                        ? await registry.ReadAsync(row.DefinitionId, row.Receipt, token) : null;
                    items.Add(definition is null ? Unavailable(row.KpiId,row.DefinitionId,row.Scope,false)
                        : Item(definition,row.Receipt,false,"certified_option"));
                }
                catch (InvalidDataException)
                {
                    items.Add(Unavailable(row.KpiId,row.DefinitionId,row.Scope,false));
                }
            }
        }

        var response = new ManagementKpiPage(active.Version, access.OrganizationVersion, day, mode,
            items.ToArray(), nextCursor);
        await RecordAsync(access, "management-kpi-catalog", response, token);
        await tx.CommitAsync(token);
        return response;
    }

    private static ManagementKpiItem Item(RegistryKpiDefinition d, string? receipt, bool disabled, string status) =>
        new(d.KpiId,d.Id,d.EntityId,d.Name,d.Unit,d.PostgreSql,d.Owner,d.Direction,
            ProductThresholdEndpoints.Format(d.Target),ProductThresholdEndpoints.Format(d.Warn),
            ProductThresholdEndpoints.Format(d.Crit),d.EscalateAfterDays,d.Precision,receipt,disabled,status);

    private static ManagementKpiItem Unavailable(string kpi,string definition,string? scope,bool disabled) =>
        new(kpi,definition,scope,null,null,null,null,null,null,null,null,null,null,null,disabled,"data_unavailable");

    private Task RecordAsync<T>(CurrentPriorityAccess access,string resource,T response,CancellationToken token) =>
        audit.RecordAsync(new(AuditEventKind.EvidenceDelivery,access.Actor.Id,"",access.OrganizationVersion,
            EvidenceProjectionVersion.Current,resource,"configure-management",access.ScopeId,"authorized",
            AuditService.HashOf(response),null,null,null,AuditService.CurrentTraceId(),null),token);

    private int Day() => ProductBusinessCalendar.Resolve(configuration,time).Day is int day && day > 0 && day < int.MaxValue
        ? day : throw new InvalidOperationException("Product calendar unavailable.");
}
