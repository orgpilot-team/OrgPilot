using Npgsql;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackendApi.Modules.Configuration;

internal sealed class EligibleWarningReader(NpgsqlDataSource source)
{
    public async Task<KpiChange> ReadAsync(string dictionaryHash, ReplayWarningChange warning,
        CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand("""
            SELECT "DefinitionId", "ReceiptId" FROM kpi.eligible_warning_versions
            WHERE "DictionaryHash" = @dictionary AND "KpiId" = @kpi AND "EntityId" = @entity
                AND "PreviousWarn" = @previous AND "Warn" = @warning
            ORDER BY "DefinitionId", "ReceiptId" LIMIT 1
            """);
        command.Parameters.AddWithValue("dictionary", dictionaryHash);
        command.Parameters.AddWithValue("kpi", warning.KpiId);
        command.Parameters.AddWithValue("entity", warning.EntityId);
        command.Parameters.AddWithValue("previous", warning.Previous);
        command.Parameters.AddWithValue("warning", warning.Value);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidDataException("The scripted KPI warning revision requires a passing parity receipt.");
        }

        return new(warning.KpiId, reader.GetString(0), reader.GetString(1));
    }
}
