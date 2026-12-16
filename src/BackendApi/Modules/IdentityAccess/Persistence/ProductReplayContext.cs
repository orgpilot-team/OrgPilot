using System.Text.Json;
using Npgsql;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.Foundation.Configuration;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record ProductReplayDay(EvidenceProjection Projection, ReplayRun Run, DateTimeOffset Now);

internal sealed class ProductReplayContext(NpgsqlDataSource dataSource, ProductReplaySelection selection,
    ConfigurationVersionReader versions, IConfiguration configuration, TimeProvider time)
{
    private ProductReplaySelection? selected;
    internal ProductReplaySelection Selection => selected ?? selection;
    internal string DecisionReplay => selection.ReplayId;
    internal string Scene { get; private set; } = "original";
    private bool resolved;

    private async Task SelectDemoAsync(CancellationToken token)
    {
        if (resolved || !configuration.GetValue<bool>("ProductApi:WeeklyReview")) return;
        await using var command = dataSource.CreateCommand("""
            SELECT selected_replay,selected_drop,scene FROM decision_follow_up.demo_selection
            WHERE base_replay=@base AND base_drop=@day
            """);
        command.Parameters.AddWithValue("base", selection.ReplayId);
        command.Parameters.AddWithValue("day", selection.LastDropDay);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (await reader.ReadAsync(token))
        {
            selected = new(reader.GetString(0), reader.GetInt32(1));
            Scene = reader.GetString(2);
        }
        resolved = true;
    }

    internal async Task<ProductReplayDay?> ReadAsync(CancellationToken token)
    {
        await SelectDemoAsync(token);
        var (_, _, currentProductDay) = ProductBusinessCalendar.Resolve(configuration, time);
        if (await versions.ReadCurrentOrganizationAsync(currentProductDay, token) is not { } approved)
        {
            return null;
        }

        await using var command = dataSource.CreateCommand("""
            SELECT r.plan::text, p.snapshot_id, p.cutoff, p.organization_version, p.policy_version, p.organization::text
            FROM run_control.runs r
            JOIN run_control.jobs snap ON snap.run_id=r.id AND snap.stage=@snapshotStage AND snap.state='succeeded'
            JOIN scoped_evidence.projections p ON p.snapshot_id=snap.result
            WHERE r.replay_id=@replay AND r.drop_day=@drop AND r.state IN ('succeeded','incomplete')
            """);
        command.Parameters.AddWithValue("snapshotStage", ReplayStages.Snapshot);
        command.Parameters.AddWithValue("replay", Selection.ReplayId);
        command.Parameters.AddWithValue("drop", Selection.LastDropDay);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token)) return null;

        var run = JsonSerializer.Deserialize<ReplayRun>(reader.GetString(0));
        var organization = JsonSerializer.Deserialize<OrganizationRevision>(reader.GetString(5));
        var current = JsonSerializer.Deserialize<OrganizationRevision>(approved.PayloadJson);
        if (run is null || organization is null || current is null || run.ReplayId != Selection.ReplayId ||
            run.DropDay != Selection.LastDropDay || run.Cutoff != reader.GetFieldValue<DateOnly>(2) ||
            run.BusinessDate != run.Cutoff.AddDays(1) || run.Configuration.BusinessDay != run.DropDay + 1 ||
            (run.Configuration.OrganizationRevisionId ?? run.Sources.OrganizationHash()) != reader.GetString(3) ||
            reader.GetString(4) != EvidenceProjectionVersion.Current ||
            !ProductReplaySelection.IsCoveredByCurrentOrganization(organization, current))
        {
            return null;
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["DecisionFollowUp:TimeZone"] ?? "Asia/Tehran");
        var local = run.BusinessDate.ToDateTime(TimeOnly.MinValue);
        return new(new(new(reader.GetString(1), reader.GetString(3), reader.GetString(4)), organization), run,
            new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime());
    }
}
