using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace OrgPilot.Foundation.Configuration;

// Exact version and scope references, never arbitrary SQL or definition metadata from a client.
public sealed record OperationalThresholdRequest(string BaseDefinitionId, string BaseReceiptId,
    string KpiId, string EntityId, decimal? Target, decimal? Warn);

public sealed record OperationalThresholdPreview(string BaseDefinitionId, string BaseReceiptId,
    string DefinitionId, string KpiId, string EntityId, decimal? PreviousTarget, decimal? PreviousWarn,
    decimal? Target, decimal? Warn, decimal? Crit, int Direction);

// Semantic Registry port. This validates and registers an immutable metadata-only derivative.
// Configuration Service still owns current authorization, confirmation, active base and D+1 activation.
// The original evaluation parity catalog stays unchanged.
public sealed class PostgreSqlThresholdRegistry(string connectionString, IKpiVersionCatalog catalog) : IOperationalThresholdRegistry
{
    public async Task<OperationalThresholdPreview> PreviewAsync(OperationalThresholdRequest request,
        CancellationToken cancellationToken = default) =>
        (await PrepareAsync(request, cancellationToken)).Preview;

    public async Task<OperationalThresholdPreview> RegisterAsync(OperationalThresholdRequest request,
        string confirmedDefinitionId, CancellationToken cancellationToken = default)
    {
        var (preview, payload) = await PrepareAsync(request, cancellationToken);
        if (preview.DefinitionId != confirmedDefinitionId)
        {
            throw new InvalidOperationException("Threshold preview differs from the confirmed definition.");
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT kpi.register_operational_threshold(@base, @receipt, @payload)
            """, connection);
        command.Parameters.AddWithValue("base", preview.BaseDefinitionId);
        command.Parameters.AddWithValue("receipt", preview.BaseReceiptId);
        command.Parameters.AddWithValue("payload", payload);
        if (await command.ExecuteScalarAsync(cancellationToken) is not string id || id != preview.DefinitionId)
        {
            throw new InvalidDataException("Semantic Registry returned a different definition identity.");
        }

        return preview;
    }

    private async Task<(OperationalThresholdPreview Preview, string Payload)> PrepareAsync(
        OperationalThresholdRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.BaseDefinitionId) || string.IsNullOrWhiteSpace(request.BaseReceiptId) ||
            string.IsNullOrWhiteSpace(request.KpiId) || string.IsNullOrWhiteSpace(request.EntityId))
        {
            throw new ArgumentException("Exact base, receipt, KPI and entity references are required.");
        }

        var eligible = await catalog.FindOperationalBaseAsync(request.BaseDefinitionId, request.BaseReceiptId, cancellationToken);
        if (eligible is null || eligible.KpiId != request.KpiId || eligible.EntityId != request.EntityId)
        {
            throw new InvalidDataException("The exact base KPI and entity must have a valid eligibility receipt.");
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT "KpiId", "EntityId", "Name", "Unit", "Direction", "Rule", "Target", "Warn", "Crit",
                "EscalateAfterDays", "Dimension", "Owner", "Precision", "ReferenceSql", "PostgreSql",
                "Dependencies", "Window", "DictionaryHash"
            FROM kpi.product_threshold_bases
            WHERE "Id" = @base AND "ReceiptId" = @receipt
            """, connection);
        command.Parameters.AddWithValue("base", request.BaseDefinitionId);
        command.Parameters.AddWithValue("receipt", request.BaseReceiptId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidDataException("Registered threshold base is unavailable.");
        }

        var original = new DefinitionIdentity("", reader.GetString(0), reader.GetString(1), reader.GetString(2),
            reader.GetString(3), reader.GetInt32(4), reader.GetString(5), Number(reader, 6), Number(reader, 7),
            Number(reader, 8), reader.GetInt32(9), reader.IsDBNull(10) ? null : reader.GetString(10),
            reader.GetString(11), reader.IsDBNull(12) ? null : reader.GetInt32(12), reader.GetString(13),
            reader.GetString(14), reader.GetFieldValue<string[]>(15), reader.GetInt32(16), reader.GetString(17));
        if (Fingerprint(JsonSerializer.Serialize(original)) != request.BaseDefinitionId ||
            original.KpiId != request.KpiId || original.EntityId != request.EntityId)
        {
            throw new InvalidDataException("Registered base identity or scope differs from the exact request.");
        }

        // Preserve the canonical base representation of fields whose numeric values
        // have not changed. Only newly supplied values need decimal normalization.
        var target = request.Target == original.Target ? original.Target : Normalize(request.Target);
        var warn = request.Warn == original.Warn ? original.Warn : Normalize(request.Warn);
        if ((target == original.Target && warn == original.Warn) ||
            original.Direction is not (1 or -1) || original.EscalateAfterDays < 0 ||
            (warn is null) != (original.Crit is null) ||
            (warn is { } w && original.Crit is { } c && Unfavorable(original.Direction, w, c)) ||
            (target is { } t && warn is { } warning && Unfavorable(original.Direction, t, warning)))
        {
            throw new InvalidDataException("Target/Warn change is empty or contradicts KPI thresholds.");
        }

        var payload = JsonSerializer.Serialize(original with { Target = target, Warn = warn });
        var preview = new OperationalThresholdPreview(request.BaseDefinitionId, request.BaseReceiptId,
            Fingerprint(payload), original.KpiId, original.EntityId, original.Target, original.Warn,
            target, warn, original.Crit, original.Direction);
        return (preview, payload);
    }

    private static bool Unfavorable(int direction, decimal value, decimal minimum) =>
        direction == 1 ? value < minimum : value > minimum;

    private static decimal? Number(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetDecimal(ordinal);

    private static decimal? Normalize(decimal? value) => value is { } number
        ? decimal.Parse(number.ToString("G29", CultureInfo.InvariantCulture), NumberStyles.Float,
            CultureInfo.InvariantCulture) : null;

    private static string Fingerprint(string json) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));

    // Exact existing KpiDefinition serialization order and numeric Window encoding.
    // A dedicated private contract avoids a dependency from Foundation onto Worker.
    private sealed record DefinitionIdentity(string Id, string KpiId, string EntityId, string Name, string Unit,
        int Direction, string Rule, decimal? Target, decimal? Warn, decimal? Crit, int EscalateAfterDays,
        string? Dimension, string Owner, int? Precision, string ReferenceSql, string PostgreSql,
        IReadOnlyList<string> Dependencies, int Window, string DictionaryHash);
}
