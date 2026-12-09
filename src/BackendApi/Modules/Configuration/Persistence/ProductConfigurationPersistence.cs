using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

internal sealed class ProductConfigurationPersistence(ConfigurationDbContext db, NpgsqlDataSource source)
    : IProductConfigurationPersistence
{
    public Task<IProductConfigurationTransaction> BeginConfirmationAsync(CancellationToken cancellationToken) =>
        BeginAsync(IsolationLevel.Serializable, cancellationToken);

    public Task<IProductConfigurationTransaction> BeginConsistentReadAsync(CancellationToken cancellationToken) =>
        BeginAsync(IsolationLevel.RepeatableRead, cancellationToken);

    private async Task<IProductConfigurationTransaction> BeginAsync(IsolationLevel isolation,
        CancellationToken cancellationToken) =>
        new ProductConfigurationTransaction(await db.Database.BeginTransactionAsync(isolation, cancellationToken));

    public Task<bool> OwnsCandidateAsync(string id, string actorId, CandidateKind kind, string commandPrefix,
        string? key, CancellationToken cancellationToken) =>
        db.Candidates.AsNoTracking().AnyAsync(row => row.Id == id && row.ActorId == actorId &&
            row.Kind == kind && row.CommandId.StartsWith(commandPrefix) && (key == null || row.Key == key),
            cancellationToken);

    public async Task<IReadOnlyList<CertifiedRegistrationOption>> ReadCertifiedOptionsAsync(string[] scopes,
        string[] registered, string? after, int limit, CancellationToken cancellationToken)
    {
        var rows = new List<CertifiedRegistrationOption>();
        await using var command = source.CreateCommand("""
            SELECT e."DefinitionId", e."KpiId", s."EntityId", min(e."ReceiptId")
            FROM kpi.eligible_versions e JOIN kpi.eligible_version_scopes s USING ("DefinitionId")
            WHERE s."EntityId"=ANY(@scopes) AND NOT (e."KpiId"=ANY(@registered))
                AND (@after IS NULL OR e."DefinitionId" COLLATE "C" > @after COLLATE "C")
            GROUP BY e."DefinitionId",e."KpiId",s."EntityId"
            ORDER BY e."DefinitionId" COLLATE "C" LIMIT @limit
            """);
        command.Parameters.AddWithValue("scopes", scopes);
        command.Parameters.AddWithValue("registered", registered);
        command.Parameters.AddWithValue("after", NpgsqlDbType.Text, (object?)after ?? DBNull.Value);
        command.Parameters.AddWithValue("limit", limit);
        await using var result = await command.ExecuteReaderAsync(cancellationToken);
        while (await result.ReadAsync(cancellationToken))
        {
            rows.Add(new(result.GetString(0), result.GetString(1), result.GetString(2), result.GetString(3)));
        }

        return rows;
    }

    private sealed class ProductConfigurationTransaction(IDbContextTransaction transaction)
        : IProductConfigurationTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken) => transaction.CommitAsync(cancellationToken);
        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
