using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.DailyAnalyticsMigrations;

[DbContext(typeof(DailyAnalyticsDbContext))]
[Migration("20261208122000_ScopedDecisionEffectReads")]
public sealed class ScopedDecisionEffectReads : Migration
{
    // Only a Backend-established transaction grant can read these persisted assessments.
    // Runtime cannot read or change them directly.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION decision_follow_up.read_scoped_effects(p_snapshot text,p_scope text,p_run text)
        RETURNS SETOF jsonb LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp
        AS $body$
        DECLARE
            pinned_cutoff date;
            pinned_organization text;
            replay text;
            current_day int;
        BEGIN
            IF NOT scoped_evidence.has_grant(p_snapshot,'decision-effects','monitor-performance',p_scope)
                THEN RETURN; END IF;
            SELECT p.cutoff,p.organization_version INTO pinned_cutoff,pinned_organization
                FROM scoped_evidence.projections p WHERE p.snapshot_id=p_snapshot;
            IF NOT FOUND THEN RETURN; END IF;

            IF p_run IS NULL THEN
                RETURN QUERY
                    SELECT jsonb_build_object('decision_id',x.decision_id,'scope_id',p_scope,
                        'evaluated_through',x.evaluated_through,'effect_status',x.status,
                        'assessment_ref',x.assessment_id,'synthetic',false)
                    FROM (
                        SELECT DISTINCT ON(a.decision_id) a.decision_id,a.evaluated_through,a.status,a.assessment_id
                        FROM decision_follow_up.effect_assessments a
                        JOIN scoped_evidence.projections p ON p.snapshot_id=a.snapshot_id
                        WHERE a.scope_id=p_scope AND a.evaluated_through<=pinned_cutoff
                            AND p.organization_version=pinned_organization
                            AND (a.assessment->>'MeasurementStartsOn')::date BETWEEN pinned_cutoff-29 AND pinned_cutoff
                        ORDER BY a.decision_id,a.evaluated_through DESC,a.recorded_at DESC,a.assessment_id
                    ) x ORDER BY x.decision_id LIMIT 257;
                RETURN;
            END IF;

            -- The answer sees the preceding day's original snapshot, never a later
            -- restatement or a decision belonging to an independent replay.
            SELECT r.replay_id,r.drop_day INTO replay,current_day FROM run_control.runs r
            WHERE r.id=p_run AND EXISTS (
                SELECT 1 FROM run_control.runs prev
                JOIN run_control.jobs j ON j.run_id=prev.id AND j.stage='snapshot' AND j.state='succeeded'
                WHERE prev.replay_id=r.replay_id AND prev.drop_day=r.drop_day-1 AND j.result=p_snapshot);
            IF NOT FOUND THEN RETURN; END IF;
            RETURN QUERY
                SELECT jsonb_build_object('decision_id',x.decision_id,'scope_id',p_scope,
                    'evaluated_through',x.evaluated_through,'effect_status',x.status,
                    'assessment_ref',x.assessment_id,
                    'synthetic',x.execution_ref LIKE 'synthetic-fixture/%')
                FROM (
                    SELECT DISTINCT ON(a.decision_id) a.decision_id,a.evaluated_through,a.status,
                        a.assessment_id,a.execution_ref
                    FROM run_control.replay_effect_assessments a
                    WHERE a.replay_id=replay AND a.scope_id=p_scope AND a.evaluated_through<=pinned_cutoff
                        AND (a.assessment->>'MeasurementStartsOn')::date BETWEEN pinned_cutoff-29 AND pinned_cutoff
                        AND EXISTS (
                            SELECT 1 FROM run_control.runs r JOIN run_control.jobs j
                                ON j.run_id=r.id AND j.stage='snapshot' AND j.state='succeeded'
                            WHERE r.replay_id=replay AND r.drop_day<current_day AND j.result=a.snapshot_id)
                    ORDER BY a.decision_id,a.evaluated_through DESC,a.assessment_id
                ) x ORDER BY x.decision_id LIMIT 257;
        END
        $body$;
        REVOKE ALL ON FUNCTION decision_follow_up.read_scoped_effects(text,text,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION decision_follow_up.read_scoped_effects(text,text,text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        "DROP FUNCTION decision_follow_up.read_scoped_effects(text,text,text);");

    protected override void BuildTargetModel(ModelBuilder modelBuilder) =>
        DecisionEffectSchemaModel.BuildBaseline(modelBuilder);
}
