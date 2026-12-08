using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace OrgPilot.BackgroundWorker.Modules.DecisionEffects;

internal sealed class PostgreSqlDecisionEffectStore(string connectionString) : IDecisionEffectStore
{
    public async Task<IReadOnlyList<ExecutedDecisionEvidence>> ReadAsync(string snapshotId, DateTimeOffset before,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT decision_id,scope_id,execution_ref,executed_at,criterion::text
            FROM decision_follow_up.read_executed_criteria(@snapshot,@before)
            """, connection);
        command.Parameters.AddWithValue("snapshot", snapshotId);
        command.Parameters.AddWithValue("before", before);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var results = new List<ExecutedDecisionEvidence>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var criterion = JsonSerializer.Deserialize<ConfirmedEffectCriterion>(reader.GetString(4))
                ?? throw new InvalidDataException("Confirmed execution has no success criterion.");
            results.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                reader.GetFieldValue<DateTimeOffset>(3), criterion));
        }

        return results;
    }

    public async Task<IReadOnlyList<ExecutedDecisionEvidence>> ReadReplayAsync(string replayId,string snapshotId,
        DateTimeOffset before,CancellationToken token)
    {
        await using var connection=new NpgsqlConnection(connectionString);
        await connection.OpenAsync(token);
        await using var command=new NpgsqlCommand("""
            WITH eligible AS (
                SELECT DISTINCT ON(h.decision_id) h.decision_id,h.state
                FROM run_control.replay_decision_history h JOIN snapshots.snapshots s ON s."Id"=@snapshot
                WHERE h.replay_id=@replay AND h.business_day<s."ReportDay"
                    AND h.state->>'OrganizationVersion'=s."Payload"#>>'{Versions,Organization}'
                ORDER BY h.decision_id,h.business_day DESC
            )
            SELECT h.decision_id,h.state#>>'{Review,Card,ScopeId}',
                (CASE WHEN h.state#>>'{Review,Card,ValidationReceiptRef}' LIKE 'synthetic-fixture/%'
                    THEN 'synthetic-fixture/' ELSE '' END) || (task.value#>>'{History,-1,Update,CommandId}'),
                (task.value#>>'{History,-1,Update,ExecutedAt}')::timestamptz,h.state#>'{Review,Card,Criterion}'
            FROM eligible h CROSS JOIN LATERAL jsonb_array_elements(h.state->'Tasks') task(value)
            WHERE h.state#>>'{Review,Status}'='1' AND task.value#>>'{Plan,StartsMeasurement}'='true'
                AND task.value#>>'{History,-1,Update,Status}'='2'
                AND (task.value#>>'{History,-1,RecordedAt}')::timestamptz<@before
                AND (task.value#>>'{History,-1,Update,ExecutedAt}')::timestamptz<@before
            ORDER BY h.decision_id
            """,connection);
        command.Parameters.AddWithValue("replay",replayId);
        command.Parameters.AddWithValue("snapshot",snapshotId);
        command.Parameters.AddWithValue("before",before);
        await using var reader=await command.ExecuteReaderAsync(token);
        var results=new List<ExecutedDecisionEvidence>();
        while(await reader.ReadAsync(token))
        {
            var criterion=JsonSerializer.Deserialize<ConfirmedEffectCriterion>(reader.GetString(4))
                ?? throw new InvalidDataException("Replay execution has no confirmed criterion.");
            results.Add(new(reader.GetGuid(0),reader.GetString(1),reader.GetString(2),
                reader.GetFieldValue<DateTimeOffset>(3),criterion));
        }
        return results;
    }

    public async Task SaveReplayAsync(string replayId,ExecutedDecisionEvidence source,string assessmentId,
        string status,EffectAssessment assessment,CancellationToken token)
    {
        await using var connection=new NpgsqlConnection(connectionString);
        await connection.OpenAsync(token);
        await using var command=new NpgsqlCommand("""
            INSERT INTO run_control.replay_effect_assessments(replay_id,assessment_id,decision_id,scope_id,
                execution_ref,snapshot_id,evaluated_through,status,assessment)
            VALUES(@replay,@id,@decision,@scope,@execution,@snapshot,@cutoff,@status,@assessment)
            ON CONFLICT DO NOTHING
            """,connection);
        command.Parameters.AddWithValue("replay",replayId);
        command.Parameters.AddWithValue("id",assessmentId);
        command.Parameters.AddWithValue("decision",source.DecisionId);
        command.Parameters.AddWithValue("scope",source.ScopeId);
        command.Parameters.AddWithValue("execution",source.ExecutionRef);
        command.Parameters.AddWithValue("snapshot",assessment.SnapshotId);
        command.Parameters.AddWithValue("cutoff",assessment.Cutoff);
        command.Parameters.AddWithValue("status",status);
        command.Parameters.AddWithValue("assessment",NpgsqlDbType.Jsonb,JsonSerializer.Serialize(assessment));
        await command.ExecuteNonQueryAsync(token);
    }

    public async Task SaveAsync(ExecutedDecisionEvidence source, string assessmentId, string status,
        EffectAssessment assessment, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            INSERT INTO decision_follow_up.effect_assessments
                (assessment_id,decision_id,execution_ref,scope_id,snapshot_id,evaluated_through,status,assessment)
            VALUES (@id,@decision,@execution,@scope,@snapshot,@cutoff,@status,@assessment)
            ON CONFLICT (assessment_id) DO NOTHING
            """, connection);
        command.Parameters.AddWithValue("id", assessmentId);
        command.Parameters.AddWithValue("decision", source.DecisionId);
        command.Parameters.AddWithValue("execution", source.ExecutionRef);
        command.Parameters.AddWithValue("scope", source.ScopeId);
        command.Parameters.AddWithValue("snapshot", assessment.SnapshotId);
        command.Parameters.AddWithValue("cutoff", assessment.Cutoff);
        command.Parameters.AddWithValue("status", status);
        command.Parameters.AddWithValue("assessment", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(assessment));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
