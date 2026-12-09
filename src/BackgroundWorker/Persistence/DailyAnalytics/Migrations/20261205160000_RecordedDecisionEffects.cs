using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.DailyAnalyticsMigrations;

[DbContext(typeof(DailyAnalyticsDbContext))]
[Migration("20261205160000_RecordedDecisionEffects")]
public sealed class RecordedDecisionEffects : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE INDEX decision_history_cutoff ON decision_follow_up.history (recorded_at,decision_id,revision DESC);

        CREATE FUNCTION decision_follow_up.read_executed_criteria(p_snapshot text,p_before timestamptz)
        RETURNS TABLE (decision_id uuid, scope_id text, execution_ref text, executed_at timestamptz, criterion jsonb)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
            WITH eligible_history AS (
                SELECT DISTINCT ON (h.decision_id) h.decision_id,h.state
                FROM decision_follow_up.history h
                JOIN snapshots.snapshots s ON s."Id" = p_snapshot
                WHERE h.recorded_at < p_before AND h.state->>'OrganizationVersion' = s."Payload"#>>'{Versions,Organization}'
                ORDER BY h.decision_id,h.revision DESC
            )
            SELECT h.decision_id,h.state#>>'{Review,Card,ScopeId}',
                task.value#>>'{History,-1,Update,CommandId}',
                (task.value#>>'{History,-1,Update,ExecutedAt}')::timestamptz,
                h.state#>'{Review,Card,Criterion}'
            FROM eligible_history h
            CROSS JOIN LATERAL jsonb_array_elements(h.state->'Tasks') task(value)
            WHERE h.state#>>'{Review,Status}' = '1'
                AND task.value#>>'{Plan,StartsMeasurement}' = 'true'
                AND task.value#>>'{History,-1,Update,Status}' = '2'
                AND (task.value#>>'{History,-1,RecordedAt}')::timestamptz < p_before
                AND (task.value#>>'{History,-1,Update,ExecutedAt}')::timestamptz < p_before
            ORDER BY h.decision_id
        $body$;

        CREATE TABLE decision_follow_up.effect_assessments (
            assessment_id text PRIMARY KEY,
            decision_id uuid NOT NULL REFERENCES decision_follow_up.decisions(id),
            execution_ref text NOT NULL,
            scope_id text NOT NULL,
            snapshot_id varchar(64) NOT NULL REFERENCES snapshots.snapshots("Id"),
            evaluated_through date NOT NULL,
            status text NOT NULL CHECK (status IN ('too_early','insufficient_data','not_isolatable',
                'improved','worsened','no_change')),
            assessment jsonb NOT NULL CHECK (jsonb_typeof(assessment) = 'object'),
            recorded_at timestamptz NOT NULL DEFAULT clock_timestamp()
        );
        CREATE INDEX assessments_by_decision ON decision_follow_up.effect_assessments
            (decision_id,evaluated_through DESC,recorded_at DESC);
        REVOKE ALL ON FUNCTION decision_follow_up.read_executed_criteria(text,timestamptz) FROM PUBLIC;
        REVOKE ALL ON decision_follow_up.effect_assessments FROM PUBLIC;
        GRANT USAGE ON SCHEMA decision_follow_up TO orgpilot_worker;
        GRANT EXECUTE ON FUNCTION decision_follow_up.read_executed_criteria(text,timestamptz) TO orgpilot_worker;
        GRANT SELECT, INSERT ON decision_follow_up.effect_assessments TO orgpilot_worker;
        GRANT SELECT (decision_id,scope_id,execution_ref,evaluated_through,status,recorded_at)
            ON decision_follow_up.effect_assessments TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE decision_follow_up.effect_assessments;
        DROP FUNCTION decision_follow_up.read_executed_criteria(text,timestamptz);
        DROP INDEX decision_follow_up.decision_history_cutoff;
        REVOKE USAGE ON SCHEMA decision_follow_up FROM orgpilot_worker;
        """);
}
