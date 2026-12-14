using System.Text.Json;
using Npgsql;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record ScheduledReport(string Id, string ActorId, string ScopeId, EvidenceSnapshot Snapshot,
    string ConfigurationVersion, int ReportDay, DateTime Deadline, bool Exported, int ExpectedManagers);

internal sealed record ScheduledRestatement(ScheduledReport Report,string PreviousRef,string OriginalRef,string Reason);

internal sealed record SettledWriter(string State, string? Input, string? Narrative,
    IReadOnlyList<AcceptedWriterInsight> Insights);

internal sealed class PostgreSqlScheduledReportStore(NpgsqlDataSource source)
{
    internal async Task<string?> ReadRecoveryRunAsync(string replayId, int drop, CancellationToken token)
    {
        await using var command = source.CreateCommand("SELECT report_analysis.read_report_recovery_run(@replay,@drop)");
        command.Parameters.AddWithValue("replay", replayId);
        command.Parameters.AddWithValue("drop", drop);
        return await command.ExecuteScalarAsync(token) as string;
    }

    internal async Task<IReadOnlyList<ScheduledReport>> ReadReportsAsync(string runId, CancellationToken token)
    {
        await using var command = source.CreateCommand("""
            SELECT * FROM report_analysis.read_scheduled_reports(@run)
            """);
        command.Parameters.AddWithValue("run", runId);
        var reports = new List<ScheduledReport>();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
        {
            reports.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                new(reader.GetString(3), reader.GetString(4), reader.GetString(5)), reader.GetString(6),
                reader.GetInt32(7), reader.GetDateTime(8), reader.GetBoolean(9), reader.GetInt32(10)));
        }

        return reports;
    }

    internal async Task<int> ExpectedRestatementsAsync(string runId, CancellationToken token)
    {
        await using var command = source.CreateCommand("SELECT report_analysis.expected_restatements(@run)");
        command.Parameters.AddWithValue("run", runId);
        return (int)(await command.ExecuteScalarAsync(token)
            ?? throw new InvalidDataException("Restatement coverage is unavailable."));
    }

    internal async Task<IReadOnlyList<ScheduledRestatement>> ReadRestatementsAsync(string runId,CancellationToken token)
    {
        await using var command = source.CreateCommand("SELECT * FROM report_analysis.read_restatement_reports(@run)");
        command.Parameters.AddWithValue("run",runId);
        var results = new List<ScheduledRestatement>();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
        {
            var report = new ScheduledReport(reader.GetString(0),reader.GetString(1),reader.GetString(2),
                new(reader.GetString(3),reader.GetString(4),reader.GetString(5)),reader.GetString(6),
                reader.GetInt32(7),reader.GetDateTime(8),reader.GetBoolean(9),reader.GetInt32(10));
            results.Add(new(report,reader.GetString(11),reader.GetString(12),reader.GetString(13)));
        }
        return results;
    }

    internal async Task<SettledWriter?> ReadWriterAsync(string runId, string jobId, CancellationToken token)
    {
        await using var command = source.CreateCommand("""
            SELECT w.*,report_analysis.read_scheduled_metric_proofs(@run,@job)::text
            FROM report_analysis.read_scheduled_writer(@run,@job) w
            """);
        command.Parameters.AddWithValue("run", runId);
        command.Parameters.AddWithValue("job", jobId);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token))
        {
            return null;
        }

        using var insights = JsonDocument.Parse(reader.GetString(3));
        using var proofs = JsonDocument.Parse(reader.GetString(4));
        return new(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            insights.RootElement.EnumerateArray().Select(item => new AcceptedWriterInsight(
                item.GetProperty("block_id").GetString()!, item.GetProperty("episode_id").GetString()!,
                item.GetProperty("analysis_output").Clone(),
                proofs.RootElement.GetProperty(item.GetProperty("block_id").GetString()!).Clone())).ToArray());
    }
}
