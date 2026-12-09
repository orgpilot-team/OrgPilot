using System.Text.Json;
using Npgsql;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackgroundWorker.Persistence;

// This adapter reads only the configuration-owned contract for approved versions.
public sealed class ActiveConfigurationReader(string connectionString)
{
    public async Task<ConfigurationVersionReferences> ReadAsync(int reportDay, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT a."Id", a."Kind", a."Key", a."EffectiveDay", a."CommandId", a."DefinitionId", a."ThresholdProof", a."Disabled"
            FROM configuration.approved_versions a
            WHERE a."EffectiveDay" <= @day AND a."ApprovedDay" < @day AND a."CommandId" NOT LIKE 'replay:%'
              AND NOT EXISTS (SELECT 1 FROM configuration.approved_versions b
                  WHERE b."Kind" = a."Kind" AND b."Key" = a."Key"
                    AND b."EffectiveDay" > a."EffectiveDay"
                    AND b."EffectiveDay" <= @day AND b."ApprovedDay" < @day AND b."CommandId" NOT LIKE 'replay:%')
            """, connection);
        command.Parameters.AddWithValue("day", reportDay);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var candidates = new List<VersionRow>();
        while (await reader.ReadAsync(cancellationToken))
        {
            candidates.Add(new(reader.GetString(0), (CandidateKind)reader.GetInt32(1), reader.GetString(2), reader.GetInt32(3),
                reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : JsonSerializer.Deserialize<OperationalThresholdProof>(reader.GetString(6)),
                reader.GetBoolean(7)));
        }

        var active = ActiveVersionSelection.Select(reportDay, candidates);
        var ids = active.Select(row => row.Id).ToArray();
        return new(reportDay, IntakeFingerprint.Of(ids), active.SingleOrDefault(row => row.Kind == CandidateKind.Organization)?.Id,
            active.Where(row => row.Kind == CandidateKind.KpiDefinition).Select(row => new KpiVersionReference(row.Key,
                row.DefinitionId ?? throw new InvalidDataException("Approved KPI version is missing."))
                { ThresholdProof = row.ThresholdProof, Disabled = row.Disabled }).ToArray(),
            active.Where(row => row.Kind == CandidateKind.ManagerPriority).Select(row => new ManagerPriorityVersionReference(row.Key, row.Id)).ToArray(),
            ids);
    }

    private sealed record VersionRow(string Id, CandidateKind Kind, string Key, int EffectiveDay,
        string CommandId, string? DefinitionId, OperationalThresholdProof? ThresholdProof, bool Disabled) : IConfigurationVersionCandidate;
}
