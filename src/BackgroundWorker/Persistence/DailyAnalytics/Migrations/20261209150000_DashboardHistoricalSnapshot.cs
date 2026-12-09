using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.DailyAnalyticsMigrations;

[DbContext(typeof(DailyAnalyticsDbContext))]
[Migration("20261209150000_DashboardHistoricalSnapshot")]
public sealed class DashboardHistoricalSnapshot : Migration
{
    // Resolve only internal identity; product policy intersects current and historical grants.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION scoped_evidence.resolve_dashboard_snapshot(p_cutoff date)
        RETURNS text LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            WITH candidates AS MATERIALIZED (
                SELECT snapshot_id FROM scoped_evidence.projections WHERE cutoff=p_cutoff
            ), corrections AS MATERIALIZED (
                SELECT DISTINCT corrected.snapshot_id, rr.original_snapshot_id AS root_id,
                    newer.replay_id, newer.drop_day
                FROM run_control.restatement_results rr
                JOIN run_control.runs newer ON newer.id=rr.run_id AND newer.state='succeeded'
                JOIN run_control.runs original ON original.id=rr.original_run_id
                    AND original.state='succeeded' AND original.replay_id=newer.replay_id
                    AND original.drop_day<newer.drop_day
                JOIN report_evidence.daily_results result ON result."Id"=rr.result_id
                JOIN candidates corrected ON corrected.snapshot_id=result."SnapshotId"
                JOIN candidates root ON root.snapshot_id=rr.original_snapshot_id
                WHERE corrected.snapshot_id<>root.snapshot_id
            ), chain AS (
                SELECT min(root_id) AS root_id, max(drop_day) AS newest
                FROM corrections HAVING count(DISTINCT root_id)=1 AND count(DISTINCT replay_id)=1
            ), complete_chain AS (
                SELECT chain.* FROM chain WHERE NOT EXISTS (
                    SELECT 1 FROM candidates c WHERE c.snapshot_id<>chain.root_id
                        AND NOT EXISTS (SELECT 1 FROM corrections x WHERE x.snapshot_id=c.snapshot_id)
                )
            ), latest AS (
                SELECT DISTINCT c.snapshot_id FROM corrections c
                JOIN complete_chain chain ON c.root_id=chain.root_id AND c.drop_day=chain.newest
            )
            SELECT CASE WHEN (SELECT count(*) FROM candidates)=1 THEN (SELECT min(snapshot_id) FROM candidates)
                WHEN (SELECT count(*) FROM latest)=1 THEN (SELECT min(snapshot_id) FROM latest) END
        $body$;
        REVOKE ALL ON FUNCTION scoped_evidence.resolve_dashboard_snapshot(date) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION scoped_evidence.resolve_dashboard_snapshot(date) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP FUNCTION scoped_evidence.resolve_dashboard_snapshot(date);");

}
