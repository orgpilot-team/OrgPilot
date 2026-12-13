using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.DailyAnalyticsMigrations;

[DbContext(typeof(DailyAnalyticsDbContext))]
[Migration("20261212122000_ScopedHomeDecisionImpact")]
public sealed class ScopedHomeDecisionImpact : Migration
{
    // Keep the existing effect grant, 30-day lookback and product-only assessment store.
    // Resolve earlier dates through the same validated snapshot chain as historical Dashboard reads.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION decision_follow_up.read_scoped_home_impact(p_snapshot text,p_scope text,
            p_decision uuid,p_execution text,p_anchor date,p_recorded date,p_days int,p_through date)
        RETURNS TABLE(assessment_id text,snapshot_id text,evaluated_through date,status text,
            recorded_at timestamptz,assessment jsonb)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog AS $body$
            SELECT a.assessment_id,a.snapshot_id,a.evaluated_through,a.status,a.recorded_at,a.assessment
            FROM scoped_evidence.projections current_pin
            JOIN decision_follow_up.effect_assessments a ON a.decision_id=p_decision
                AND a.scope_id=p_scope AND a.execution_ref=p_execution
            JOIN scoped_evidence.projections observed_pin ON observed_pin.snapshot_id=a.snapshot_id
                AND observed_pin.organization_version=current_pin.organization_version
                AND observed_pin.policy_version=current_pin.policy_version
                AND observed_pin.cutoff=a.evaluated_through
            WHERE current_pin.snapshot_id=p_snapshot
                AND scoped_evidence.has_grant(p_snapshot,'decision-effects','monitor-performance',p_scope)
                AND p_anchor BETWEEN current_pin.cutoff-29 AND current_pin.cutoff
                AND p_days BETWEEN 3 AND 5
                AND a.evaluated_through BETWEEN greatest(p_anchor,p_recorded) AND least(current_pin.cutoff,p_through)
                AND a.assessment->>'DecisionId'=p_decision::text
                AND a.assessment->>'SnapshotId'=a.snapshot_id
                AND a.assessment->>'MeasurementStartsOn'=p_anchor::text
                AND a.assessment->>'MeasurementEndsOn'=(p_anchor+p_days-1)::text
                AND a.assessment->>'Cutoff'=a.evaluated_through::text
                AND (a.snapshot_id=p_snapshot OR a.evaluated_through<current_pin.cutoff
                    AND scoped_evidence.resolve_dashboard_snapshot(a.evaluated_through)=a.snapshot_id)
            ORDER BY a.evaluated_through DESC,a.recorded_at DESC,a.assessment_id
            LIMIT 101
        $body$;
        REVOKE ALL ON FUNCTION decision_follow_up.read_scoped_home_impact(text,text,uuid,text,date,date,int,date) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION decision_follow_up.read_scoped_home_impact(text,text,uuid,text,date,date,int,date)
            TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        "DROP FUNCTION decision_follow_up.read_scoped_home_impact(text,text,uuid,text,date,date,int,date);");
}
