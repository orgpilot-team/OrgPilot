using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.DailyAnalyticsMigrations;

[DbContext(typeof(DailyAnalyticsDbContext))]
[Migration("20261209161000_DashboardAvailableDates")]
public sealed class DashboardAvailableDates : Migration
{
    // Internal metadata only. The application intersects current and historical
    // authority before returning any of these dates or their correction metadata.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION scoped_evidence.read_dashboard_dates(p_from date,p_through date)
        RETURNS TABLE(data_through date,snapshot_id text,correction_reason text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            WITH dates AS MATERIALIZED (
                SELECT DISTINCT p.cutoff FROM scoped_evidence.projections p
                WHERE p_from<=p_through AND p_through-p_from<=30
                    AND p.cutoff BETWEEN p_from AND p_through
            ), resolved AS MATERIALIZED (
                SELECT cutoff,scoped_evidence.resolve_dashboard_snapshot(cutoff) AS snapshot_id FROM dates
            )
            SELECT r.cutoff,r.snapshot_id,c.reason
            FROM resolved r LEFT JOIN LATERAL (
                SELECT CASE WHEN count(DISTINCT rr.reason)=1 THEN min(rr.reason) END AS reason
                FROM run_control.restatement_results rr
                JOIN run_control.runs newer ON newer.id=rr.run_id AND newer.state='succeeded'
                JOIN run_control.runs original ON original.id=rr.original_run_id AND original.state='succeeded'
                    AND newer.replay_id=original.replay_id AND newer.drop_day>original.drop_day
                JOIN report_evidence.daily_results result ON result."Id"=rr.result_id
                    AND result."SnapshotId"=r.snapshot_id
                JOIN scoped_evidence.projections root ON root.snapshot_id=rr.original_snapshot_id
                    AND root.cutoff=r.cutoff
                WHERE rr.original_snapshot_id<>r.snapshot_id
            ) c ON true
            WHERE r.snapshot_id IS NOT NULL
            ORDER BY r.cutoff DESC
        $body$;
        REVOKE ALL ON FUNCTION scoped_evidence.read_dashboard_dates(date,date) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION scoped_evidence.read_dashboard_dates(date,date) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP FUNCTION scoped_evidence.read_dashboard_dates(date,date);");
}
