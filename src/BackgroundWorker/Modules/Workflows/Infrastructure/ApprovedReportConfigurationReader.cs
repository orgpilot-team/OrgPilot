using System.Text.Json;
using Npgsql;
using OrgPilot.BackgroundWorker.Modules.Workflows;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackgroundWorker.Persistence;

internal sealed class ApprovedReportConfigurationReader(string connectionString) : IApprovedReportConfigurationReader
{
    public async Task<ApprovedReportConfiguration> ReadPinnedAsync(ConfigurationVersionReferences references,
        CancellationToken cancellationToken)
    {
        var expected = references.ManagerPriorities.ToDictionary(priority => priority.CandidateId,
            priority => (Kind: CandidateKind.ManagerPriority, Key: priority.ManagerId), StringComparer.Ordinal);
        if (references.OrganizationRevisionId is { } revisionId)
        {
            expected.Add(revisionId, (CandidateKind.Organization, "ORG"));
        }

        if (expected.Count == 0)
        {
            return new(null, []);
        }

        if (expected.Keys.Any(id => !references.CandidateIds.Contains(id)))
        {
            throw new InvalidDataException("Report configuration contains an unpinned candidate.");
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT "Id", "Kind", "Key", "PayloadJson"
            FROM configuration.approved_report_inputs
            WHERE "Id" = ANY(@ids) AND "EffectiveDay" <= @day AND "ApprovedDay" < @day
            """, connection);
        command.Parameters.AddWithValue("ids", expected.Keys.ToArray());
        command.Parameters.AddWithValue("day", references.BusinessDay);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        OrganizationRevision? organization = null;
        var priorities = new List<ManagerPriority>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var kind = (CandidateKind)reader.GetInt32(1);
            var key = reader.GetString(2);
            if (!expected.Remove(reader.GetString(0), out var pin) || pin != (kind, key))
            {
                throw new InvalidDataException("Approved report configuration differs from the pinned reference.");
            }

            var payload = reader.GetString(3);
            if (kind == CandidateKind.Organization)
            {
                organization = JsonSerializer.Deserialize<OrganizationRevision>(payload)
                    ?? throw new InvalidDataException("Missing organization revision.");
            }
            else
            {
                var priority = JsonSerializer.Deserialize<ManagerPriority>(payload);
                if (priority?.ManagerId != key)
                {
                    throw new InvalidDataException("Pinned manager priority belongs to a different manager.");
                }

                priorities.Add(priority);
            }
        }
        if (expected.Count != 0)
        {
            throw new InvalidDataException("Pinned report configuration is unavailable.");
        }

        return new(organization, priorities.OrderBy(priority => priority.ManagerId, StringComparer.Ordinal).ToArray());
    }
}
