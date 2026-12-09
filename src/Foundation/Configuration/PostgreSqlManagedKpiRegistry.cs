using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace OrgPilot.Foundation.Configuration;

public sealed record RegistryKpiDefinition(string Id, string KpiId, string EntityId, string Name, string Unit,
    int Direction, string Rule, decimal? Target, decimal? Warn, decimal? Crit, int EscalateAfterDays,
    string? Dimension, string Owner, int? Precision, string ReferenceSql, string PostgreSql,
    IReadOnlyList<string> Dependencies, int Window, string DictionaryHash)
{
    public string CanonicalJson() => JsonSerializer.Serialize(this with { Id = "" });
    public string Fingerprint() => Hash(CanonicalJson());
    internal static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

public sealed record ManagedKpiDraft(string KpiId, string EntityId, string Name, string Unit, string Sql,
    int Direction, decimal? Target, decimal? Warn, decimal? Crit, int EscalateAfterDays, int Precision);
public sealed record ManagedKpiPreview(RegistryKpiDefinition Definition, string? BaseDefinitionId,
    string? BaseReceiptId, OperationalThresholdProof Proof, string ValidationMode);

public sealed class PostgreSqlManagedKpiRegistry(string connectionString, IKpiVersionCatalog catalog) : IManagedKpiRegistry
{
    public async Task<RegistryKpiDefinition?> ReadAsync(string definitionId, string receiptId, CancellationToken token)
    {
        if (await catalog.FindOperationalBaseAsync(definitionId, receiptId, token) is null)
        {
            return null;
        }
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(token);
        await using var command = new NpgsqlCommand("""
            SELECT "KpiId","EntityId","Name","Unit","Direction","Rule","Target","Warn","Crit",
                "EscalateAfterDays","Dimension","Owner","Precision","ReferenceSql","PostgreSql",
                "Dependencies","Window","DictionaryHash"
            FROM kpi.product_threshold_bases WHERE "Id"=@id AND "ReceiptId"=@receipt
            """, connection);
        command.Parameters.AddWithValue("id", definitionId);
        command.Parameters.AddWithValue("receipt", receiptId);
        await using var r = await command.ExecuteReaderAsync(token);
        if (!await r.ReadAsync(token))
        {
            return null;
        }
        var value = new RegistryKpiDefinition(definitionId, r.GetString(0), r.GetString(1), r.GetString(2),
            r.GetString(3), r.GetInt32(4), r.GetString(5), Number(r, 6), Number(r, 7), Number(r, 8),
            r.GetInt32(9), r.IsDBNull(10) ? null : r.GetString(10), r.GetString(11),
            r.IsDBNull(12) ? null : r.GetInt32(12), r.GetString(13), r.GetString(14),
            r.GetFieldValue<string[]>(15), r.GetInt32(16), r.GetString(17));
        if (value.Fingerprint() != definitionId)
        {
            throw new InvalidDataException("Registered definition identity is invalid.");
        }
        return value;
    }

    public async Task<string> ResolveManagementReceiptAsync(string id, OperationalThresholdProof proof, CancellationToken token)
    {
        if (await catalog.FindOperationalEligibleAsync(id, proof, token) is null)
        {
            throw new InvalidDataException("Current KPI is not eligible.");
        }
        if (id == proof.CertifiedDefinitionId)
        {
            return proof.CertifiedReceiptId;
        }
        if (proof.CertifiedReceiptId == NativeReceipt(proof.CertifiedDefinitionId))
        {
            return NativeReceipt(id);
        }
        return MetadataReceipt(id, await OriginalReceiptAsync(proof.CertifiedDefinitionId, proof.CertifiedReceiptId, token));
    }

    public async Task<ManagedKpiPreview> PreviewAsync(ManagedKpiDraft draft, string owner,
        string? baseDefinitionId, string? baseReceiptId, CancellationToken token)
    {
        if (!NativeKpiSql.ValidId(draft.KpiId) || !NativeKpiSql.ValidId(draft.EntityId) ||
            !NativeKpiSql.ValidId(owner) || string.IsNullOrWhiteSpace(draft.Name) || draft.Name.Length > 200 ||
            draft.Name.Any(char.IsControl) || string.IsNullOrWhiteSpace(draft.Unit) || draft.Unit.Length > 50 ||
            draft.Unit.Any(char.IsControl) || draft.Direction is not (1 or -1) ||
            draft.Precision is < 0 or > 12 || draft.EscalateAfterDays is < 0 or > 3650 ||
            !ValidThresholds(draft.Direction, draft.Target, draft.Warn, draft.Crit) ||
            (baseDefinitionId is null) != (baseReceiptId is null))
        {
            throw new InvalidDataException("Invalid managed KPI metadata.");
        }
        RegistryKpiDefinition? current = null;
        if (baseDefinitionId is not null && baseReceiptId is not null)
        {
            current = await ReadAsync(baseDefinitionId, baseReceiptId, token)
                ?? throw new InvalidDataException("The exact management base is not eligible.");
            if (current.KpiId != draft.KpiId ||
                (current.EntityId != draft.EntityId && current.DictionaryHash != NativeKpiSql.Policy))
            {
                throw new InvalidDataException("KPI identity and certified evaluation scope cannot be reassigned.");
            }
        }
        RegistryKpiDefinition next;
        string mode;
        if (current is null || current.DictionaryHash == NativeKpiSql.Policy)
        {
            if (!draft.KpiId.StartsWith("P_", StringComparison.Ordinal) || draft.KpiId.Length < 3)
            {
                throw new InvalidDataException("Native product KPI identifiers use the P_ namespace.");
            }
            var plan = NativeKpiSql.Parse(draft.Sql, draft.EntityId);
            await CheckSqlAsync(plan, token);
            next = new("", draft.KpiId, draft.EntityId, draft.Name, draft.Unit, draft.Direction, "threshold",
                Preserve(draft.Target, current?.Target), Preserve(draft.Warn, current?.Warn), Preserve(draft.Crit, current?.Crit),
                draft.EscalateAfterDays, null, owner, draft.Precision, "", plan.Sql, [plan.Source], 0, NativeKpiSql.Policy);
            mode = NativeKpiSql.Policy;
        }
        else
        {
            if (draft.Sql != current.PostgreSql || draft.Name != current.Name || draft.Unit != current.Unit ||
                draft.Direction != current.Direction || draft.Precision != current.Precision)
            {
                throw new InvalidDataException("Certified calculation metadata cannot be replaced by metadata editing.");
            }
            next = current with { Id = "", Target = Preserve(draft.Target, current.Target),
                Warn = Preserve(draft.Warn, current.Warn), Crit = Preserve(draft.Crit, current.Crit),
                EscalateAfterDays = draft.EscalateAfterDays, Owner = owner };
            mode = "product-metadata-v1";
        }
        next = next with { Id = next.Fingerprint() };
        var receipt = mode == NativeKpiSql.Policy ? NativeReceipt(next.Id) :
            MetadataReceipt(next.Id, await OriginalReceiptAsync(baseDefinitionId!, baseReceiptId!, token));
        if (current?.Id == next.Id)
        {
            receipt = baseReceiptId!;
        }
        return new(next, baseDefinitionId, baseReceiptId, new(next.Id, receipt, next.EntityId), mode);
    }

    public async Task RegisterAsync(ManagedKpiPreview preview, CancellationToken token)
    {
        if (preview.Definition.Id == preview.BaseDefinitionId)
        {
            return;
        }
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(token);
        await using var command = new NpgsqlCommand("SELECT kpi.register_managed_definition(@base,@receipt,@payload)", connection);
        command.Parameters.AddWithValue("base", NpgsqlTypes.NpgsqlDbType.Text, (object?)preview.BaseDefinitionId ?? DBNull.Value);
        command.Parameters.AddWithValue("receipt", NpgsqlTypes.NpgsqlDbType.Text, (object?)preview.BaseReceiptId ?? DBNull.Value);
        command.Parameters.AddWithValue("payload", preview.Definition.CanonicalJson());
        if (await command.ExecuteScalarAsync(token) is not string id || id != preview.Definition.Id)
        {
            throw new InvalidDataException("Managed definition registration identity mismatch.");
        }
    }

    private async Task<string> OriginalReceiptAsync(string id, string receipt, CancellationToken token)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(token);
        await using var command = new NpgsqlCommand("""
            SELECT "OriginalReceiptId" FROM kpi.product_management_bases WHERE "Id"=@id AND "ReceiptId"=@receipt
            """, connection);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("receipt", receipt);
        return await command.ExecuteScalarAsync(token) as string ?? receipt;
    }

    private async Task CheckSqlAsync(NativeKpiPlan plan, CancellationToken token)
    {
        // Typed, bounded synthetic execution checks shape, aggregate and team filter.
        // No actual business result is claimed by this validation.
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await using (var setup = new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL search_path = pg_catalog; SET LOCAL statement_timeout = '3s'", connection, tx))
            await setup.ExecuteNonQueryAsync(token);
        await using var cmd = new NpgsqlCommand("WITH "+plan.PreviewCte+" "+plan.Sql, connection, tx);
        await using var r = await cmd.ExecuteReaderAsync(token);
        if (r.FieldCount != 2 || r.GetName(0) != "d" || r.GetName(1) != "value" ||
            !await r.ReadAsync(token) || r.GetFieldValue<DateOnly>(0) != new DateOnly(2026, 1, 1) ||
            Convert.ToDecimal(r.GetValue(1), CultureInfo.InvariantCulture) != plan.Expected || await r.ReadAsync(token))
        {
            throw new InvalidDataException("Native SQL validation returned an unexpected result shape.");
        }
    }

    public static bool ValidThresholds(int direction, decimal? target, decimal? warn, decimal? crit) =>
        direction is 1 or -1 && (warn is null) == (crit is null) &&
        (warn is null || crit is null || (direction == 1?warn >= crit:warn <= crit)) &&
        (target is null || warn is null || (direction == 1?target >= warn:target <= warn));
    private static decimal? Number(NpgsqlDataReader r, int i) => r.IsDBNull(i)?null:r.GetDecimal(i);
    private static decimal? Preserve(decimal? next, decimal? before) => next == before?before:next is { } d
        ? decimal.Parse(d.ToString("G29", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture):null;
    public static string NativeReceipt(string id) => RegistryKpiDefinition.Hash("product-native-v1:"+id);
    public static string MetadataReceipt(string id, string receipt) => RegistryKpiDefinition.Hash("product-metadata-v1:"+id+":"+receipt);
}
