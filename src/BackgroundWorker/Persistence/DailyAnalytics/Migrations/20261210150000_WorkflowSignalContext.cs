using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.DailyAnalyticsMigrations;

[DbContext(typeof(DailyAnalyticsDbContext))]
[Migration("20261210150000_WorkflowSignalContext")]
public sealed class WorkflowSignalContext : Migration
{
    // Do not choose arbitrarily between distinct predecessor chains for one snapshot.
    // Read only recipient-scoped, current-observation KPI signals, never raw occurrences.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION scoped_evidence.read_workflow_signals(p_snapshot text,p_scope text,p_manager text)
        RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog
        AS $workflow_signals$
            WITH authorized AS MATERIALIZED (
                SELECT 1 FROM scoped_evidence.request_grants g
                WHERE g.backend_pid=pg_catalog.pg_backend_pid()
                    AND g.transaction_id=pg_catalog.pg_current_xact_id_if_assigned()
                    AND g.snapshot_id=p_snapshot AND g.resource='workflow'
                    AND g.purpose='monitor-workflows' AND g.scope_id=p_scope AND g.manager_id=p_manager
                    AND p_scope='ORG'
            ), candidates AS MATERIALIZED (
                SELECT d."Id",d."Cutoff"
                FROM report_evidence.daily_results d
                JOIN scoped_evidence.projections p ON p.snapshot_id=d."SnapshotId" AND p.cutoff=d."Cutoff"
                WHERE d."SnapshotId"=p_snapshot AND EXISTS (SELECT 1 FROM authorized)
                LIMIT 2
            ), permitted AS MATERIALIZED (
                SELECT s."EpisodeId" AS id,s."KpiId" AS kpi,s."Dimension" AS dimension,
                    s."ScopeId" AS scope,CASE v."Status"
                        WHEN 1 THEN 'new' WHEN 2 THEN 'ongoing' WHEN 3 THEN 'escalated' END AS lifecycle
                FROM candidates d
                JOIN signals.occurrences s ON s."ResultId"=d."Id"
                JOIN signals.recipients v ON v."ResultId"=s."ResultId" AND v."EpisodeId"=s."EpisodeId"
                WHERE (SELECT count(*) FROM candidates)=1 AND v."ManagerId"=p_manager
                    AND s."ObservedOn"=d."Cutoff" AND s."QueryId" IS NOT NULL AND s."KpiId" IS NOT NULL
                    AND v."Status" BETWEEN 1 AND 3
                ORDER BY s."EpisodeId" LIMIT 257
            )
            SELECT CASE WHEN (SELECT count(*) FROM candidates)=1
                AND (SELECT count(*) FROM permitted)<=256
                THEN COALESCE((SELECT jsonb_agg(to_jsonb(x) ORDER BY x.id) FROM permitted x),'[]'::jsonb) END
        $workflow_signals$;
        REVOKE ALL ON FUNCTION scoped_evidence.read_workflow_signals(text,text,text) FROM PUBLIC;
        DO $workflow_signal_grant$
        BEGIN
            IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname='orgpilot_scoped_evidence_reader') THEN
                GRANT EXECUTE ON FUNCTION scoped_evidence.read_workflow_signals(text,text,text) TO orgpilot_scoped_evidence_reader;
            END IF;
        END $workflow_signal_grant$;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        "DROP FUNCTION scoped_evidence.read_workflow_signals(text,text,text);");
}
