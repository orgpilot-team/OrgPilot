using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace OrgPilot.Foundation.Configuration;

public sealed record EligibleKpiVersion(string KpiId, int Direction, int EscalateAfterDays,
    decimal? Warn, decimal? Crit, decimal? Target, string? EntityId = null);

public interface IKpiVersionCatalog
{
    Task<EligibleKpiVersion?> FindEligibleAsync(string definitionId, string? receiptId,
        CancellationToken cancellationToken = default);
    Task<bool> ContainsAllAsync(string[] kpiIds, CancellationToken cancellationToken = default);

    // The evaluation parity path is deliberately separate. Other catalog implementations
    // cannot accidentally admit product derivatives through their old eligibility method.
    Task<EligibleKpiVersion?> FindOperationalEligibleAsync(string definitionId, OperationalThresholdProof proof,
        CancellationToken cancellationToken = default) => Task.FromResult<EligibleKpiVersion?>(null);

}

// The KPI-owned views are the database contract used across the module boundary.
public sealed class PostgreSqlKpiCatalog(string connectionString) : IKpiVersionCatalog
{
    public async Task<EligibleKpiVersion?> FindEligibleAsync(string definitionId, string? receiptId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT "KpiId", "Direction", "EscalateAfterDays", "Warn", "Crit", "Target",
                "ReferenceSql", "PostgreSql", "ReferenceSqlHash", "PostgreSqlHash", "EntityId"
            FROM kpi.eligible_versions JOIN kpi.eligible_version_scopes USING ("DefinitionId")
            WHERE "DefinitionId" = @definition AND (@receipt IS NULL OR "ReceiptId" = @receipt)
            """, connection);
        command.Parameters.AddWithValue("definition", definitionId);
        command.Parameters.AddWithValue("receipt", NpgsqlDbType.Text, (object?)receiptId ?? DBNull.Value);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (Hash(reader.GetString(6)) == reader.GetString(8) && Hash(reader.GetString(7)) == reader.GetString(9))
            {
                return new(reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2),
                    ReadNumber(reader, 3), ReadNumber(reader, 4), ReadNumber(reader, 5), reader.GetString(10));
            }
        }
        return null;
    }

    public async Task<EligibleKpiVersion?> FindOperationalEligibleAsync(string definitionId,
        OperationalThresholdProof proof, CancellationToken cancellationToken = default)
    {
        var certified = await FindEligibleAsync(proof.CertifiedDefinitionId, proof.CertifiedReceiptId, cancellationToken);
        if (certified is null || certified.EntityId != proof.EntityId)
        {
            return null;
        }

        if (definitionId == proof.CertifiedDefinitionId)
        {
            return certified;
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT "KpiId", "EntityId", "Target", "Warn" FROM kpi.operational_threshold_derivations
            WHERE "DefinitionId" = @definition AND "BaseDefinitionId" = @base AND "BaseReceiptId" = @receipt
                AND "EntityId" = @scope
            """, connection);
        command.Parameters.AddWithValue("definition", definitionId);
        command.Parameters.AddWithValue("base", proof.CertifiedDefinitionId);
        command.Parameters.AddWithValue("receipt", proof.CertifiedReceiptId);
        command.Parameters.AddWithValue("scope", proof.EntityId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken) || reader.GetString(0) != certified.KpiId ||
            reader.GetString(1) != certified.EntityId)
        {
            return null;
        }

        var target = ReadNumber(reader, 2);
        var warn = ReadNumber(reader, 3);
        if ((warn is null) != (certified.Crit is null) ||
            (warn is { } w && certified.Crit is { } c && (certified.Direction == 1 ? w < c : w > c)) ||
            (target is { } t && warn is { } warning && (certified.Direction == 1 ? t < warning : t > warning)))
        {
            return null;
        }

        return certified with { Target = target, Warn = warn };
    }

    public async Task<bool> ContainsAllAsync(string[] kpiIds, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT count(*) FROM kpi.catalog WHERE "KpiId" = ANY(@ids)
            """, connection);
        command.Parameters.AddWithValue("ids", kpiIds);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))! == kpiIds.Length;
    }

    private static decimal? ReadNumber(NpgsqlDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : reader.GetDecimal(column);

    private static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
