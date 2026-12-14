using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261215123000_ProductReplayReadScope")]
public sealed class ProductReplayReadScope : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION scoped_evidence.read_product_replay_dates(p_replay text,p_drop int,p_from date,p_through date)
        RETURNS TABLE(cutoff date,snapshot_id text,reason text,preferred boolean)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            WITH roots AS MATERIALIZED (
                SELECT r.id,r.drop_day,p.cutoff,p.snapshot_id
                FROM run_control.runs r
                JOIN run_control.jobs j ON j.run_id=r.id AND j.stage='snapshot' AND j.state='succeeded'
                JOIN scoped_evidence.projections p ON p.snapshot_id=j.result
                WHERE r.replay_id=p_replay AND r.drop_day<=p_drop AND r.state IN ('succeeded','incomplete')
                    AND p.cutoff BETWEEN p_from AND p_through AND p_through-p_from BETWEEN 0 AND 30
            ), revisions AS (
                SELECT r.cutoff,r.snapshot_id,NULL::text AS reason,r.drop_day FROM roots r
                UNION ALL
                SELECT p.cutoff,p.snapshot_id,rr.reason,newer.drop_day
                FROM roots r
                JOIN run_control.restatement_results rr ON rr.original_run_id=r.id AND rr.original_snapshot_id=r.snapshot_id
                JOIN run_control.runs newer ON newer.id=rr.run_id AND newer.replay_id=p_replay AND newer.state='succeeded'
                    AND newer.drop_day>r.drop_day AND newer.drop_day<=p_drop
                JOIN report_evidence.daily_results result ON result."Id"=rr.result_id AND result."ReportDay"=r.drop_day+1
                JOIN scoped_evidence.projections p ON p.snapshot_id=result."SnapshotId" AND p.cutoff=r.cutoff
                    AND p.snapshot_id<>r.snapshot_id
            ), unique_revisions AS (
                SELECT DISTINCT ON (d.cutoff,d.snapshot_id) d.* FROM revisions d
                ORDER BY d.cutoff,d.snapshot_id,d.drop_day DESC
            ), ranked AS (
                SELECT d.*,rank() OVER (PARTITION BY d.cutoff ORDER BY d.drop_day DESC) AS priority
                FROM unique_revisions d
            ), resolved AS (
                SELECT d.*,count(*) FILTER (WHERE priority=1) OVER (PARTITION BY d.cutoff) AS preferred_count
                FROM ranked d
            )
            SELECT d.cutoff,d.snapshot_id,d.reason,d.priority=1 FROM resolved d
            WHERE d.preferred_count=1
            ORDER BY d.cutoff DESC,d.priority,d.snapshot_id
            LIMIT 257
        $body$;

        CREATE FUNCTION report_analysis.read_product_replay_report_versions(
            p_replay text,p_drop int,p_version text,p_before text,p_limit int)
        RETURNS TABLE(version_ref text,report_id text,report_day int,data_through date,scope_id text,
            snapshot_id text,organization_version text,policy_version text,version_kind text,
            predecessor_ref text,original_ref text,restatement_reason text,published_at timestamptz)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            WITH granted AS (
                SELECT g.manager_id,g.scope_id,g.organization_version,g.policy_version,pinned.cutoff
                FROM scoped_evidence.request_grants g
                JOIN scoped_evidence.projections pinned ON pinned.snapshot_id=g.snapshot_id
                    AND pinned.organization_version=g.organization_version AND pinned.policy_version=g.policy_version
                JOIN run_control.runs active ON active.replay_id=p_replay AND active.drop_day=p_drop
                    AND active.state IN ('succeeded','incomplete')
                JOIN run_control.jobs j ON j.run_id=active.id AND j.stage='snapshot' AND j.state='succeeded'
                    AND j.result=pinned.snapshot_id
                WHERE g.backend_pid=pg_backend_pid() AND g.transaction_id=pg_current_xact_id_if_assigned()
                    AND g.resource='report-package' AND g.purpose='monitor-performance'
            ), eligible AS (
                SELECT v.*,p.cutoff FROM report_analysis.published_versions v
                JOIN granted g ON g.manager_id=v.manager_id AND g.scope_id=v.scope_id
                    AND g.organization_version=v.organization_version AND g.policy_version=v.policy_version
                JOIN scoped_evidence.projections p ON p.snapshot_id=v.snapshot_id AND p.cutoff<=g.cutoff
                    AND p.organization_version=v.organization_version AND p.policy_version=v.policy_version
                JOIN run_control.runs published ON published.id=v.run_id AND published.replay_id=p_replay
                    AND published.drop_day<=p_drop AND published.state IN ('succeeded','incomplete')
                WHERE v.replay_id=p_replay AND v.report_day<=p_drop+1
            )
            SELECT v.version_ref,v.report_id,v.report_day,v.cutoff,v.scope_id,v.snapshot_id,
                v.organization_version,v.policy_version,v.version_kind,v.predecessor_ref,
                v.original_ref,v.restatement_reason,v.published_at
            FROM eligible v
            WHERE (p_version IS NULL OR v.version_ref=p_version)
                AND (p_before IS NULL OR EXISTS (
                    SELECT 1 FROM eligible cursor_row WHERE cursor_row.version_ref=p_before
                    AND (v.report_day,v.published_at,v.version_ref) <
                        (cursor_row.report_day,cursor_row.published_at,cursor_row.version_ref)))
            ORDER BY v.report_day DESC,v.published_at DESC,v.version_ref DESC
            LIMIT CASE WHEN p_limit BETWEEN 1 AND 501 THEN p_limit ELSE 0 END
        $body$;

        REVOKE ALL ON FUNCTION scoped_evidence.read_product_replay_dates(text,int,date,date),
            report_analysis.read_product_replay_report_versions(text,int,text,text,int) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION scoped_evidence.read_product_replay_dates(text,int,date,date),
            report_analysis.read_product_replay_report_versions(text,int,text,text,int) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_analysis.read_product_replay_report_versions(text,int,text,text,int);
        DROP FUNCTION scoped_evidence.read_product_replay_dates(text,int,date,date);
        """);
}
