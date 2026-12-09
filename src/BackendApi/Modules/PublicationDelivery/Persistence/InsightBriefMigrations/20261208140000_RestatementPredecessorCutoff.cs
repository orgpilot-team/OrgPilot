using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261208140000_RestatementPredecessorCutoff")]
public sealed class RestatementPredecessorCutoff : Migration
{
    // PostgreSQL-specific function replacement, not a physical schema change.
    // A historical retry may only observe versions from earlier knowledge drops.
    // Preserve the existing SECURITY DEFINER function, grants and model snapshot.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE OR REPLACE FUNCTION report_analysis.read_restatement_reports(p_run text)
        RETURNS TABLE(report_id text, manager_id text, scope_id text, snapshot_id text, organization_version text,
            policy_version text, configuration_version text, report_day int, due_at timestamptz,
            exported boolean, expected_managers int, previous_ref text, original_ref text, reason text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
            SELECT r."ReportId",r."ManagerId",r."ScopeId",d."SnapshotId",r."OrganizationVersion",
                p.policy_version,r."Evidence"#>>'{Versions,Configuration}',d."ReportDay",run.due_at,
                EXISTS (SELECT 1 FROM report_analysis.published_versions v WHERE v.run_id=p_run
                    AND v.report_id=r."ReportId" AND v.version_kind='restated'
                    AND v.published_at<=run.due_at),
                jsonb_array_length(p.organization->'Managers'),previous.version_ref,original.version_ref,rr.reason
            FROM run_control.restatement_results rr
            JOIN run_control.runs run ON run.id=rr.run_id AND run.state='succeeded'
            JOIN run_control.runs historical ON historical.id=rr.original_run_id
                AND historical.replay_id=run.replay_id AND historical.drop_day<run.drop_day
            JOIN report_evidence.daily_results d ON d."Id"=rr.result_id AND d."ReportDay"=historical.drop_day+1
            JOIN report_evidence.internal_reports r ON r."ResultId"=d."Id"
            JOIN scoped_evidence.projections p ON p.snapshot_id=d."SnapshotId"
                AND p.organization_version=r."OrganizationVersion"
            JOIN report_analysis.published_versions original ON original.run_id=historical.id
                AND original.manager_id=r."ManagerId" AND original.version_kind='as_reported'
                AND original.snapshot_id=rr.original_snapshot_id
                AND original.organization_version=r."OrganizationVersion"
                AND original.scope_id=r."ScopeId" AND original.policy_version=p.policy_version
                AND original.configuration_version=r."Evidence"#>>'{Versions,Configuration}'
            JOIN LATERAL (
                SELECT v.version_ref FROM report_analysis.published_versions v
                JOIN run_control.runs prior_run ON prior_run.id=v.run_id
                    AND prior_run.replay_id=run.replay_id AND prior_run.drop_day<run.drop_day
                WHERE v.replay_id=run.replay_id AND v.report_day=d."ReportDay"
                    AND v.manager_id=r."ManagerId" AND v.run_id<>p_run
                    AND (v.version_ref=original.version_ref OR v.original_ref=original.version_ref)
                ORDER BY prior_run.drop_day DESC,v.published_at DESC,v.version_ref DESC LIMIT 1
            ) previous ON true
            WHERE rr.run_id=p_run AND r."Candidate"->>'Id'=r."ReportId" AND r."Evidence"->>'Id'=r."EvidenceId"
            ORDER BY d."ReportDay",r."ManagerId"
        $body$;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE OR REPLACE FUNCTION report_analysis.read_restatement_reports(p_run text)
        RETURNS TABLE(report_id text, manager_id text, scope_id text, snapshot_id text, organization_version text,
            policy_version text, configuration_version text, report_day int, due_at timestamptz,
            exported boolean, expected_managers int, previous_ref text, original_ref text, reason text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
            SELECT r."ReportId",r."ManagerId",r."ScopeId",d."SnapshotId",r."OrganizationVersion",
                p.policy_version,r."Evidence"#>>'{Versions,Configuration}',d."ReportDay",run.due_at,
                EXISTS (SELECT 1 FROM report_analysis.published_versions v WHERE v.run_id=p_run
                    AND v.report_id=r."ReportId" AND v.version_kind='restated'),
                jsonb_array_length(p.organization->'Managers'),previous.version_ref,original.version_ref,rr.reason
            FROM run_control.restatement_results rr
            JOIN run_control.runs run ON run.id=rr.run_id AND run.state='succeeded'
            JOIN run_control.runs historical ON historical.id=rr.original_run_id
                AND historical.replay_id=run.replay_id AND historical.drop_day<run.drop_day
            JOIN report_evidence.daily_results d ON d."Id"=rr.result_id AND d."ReportDay"=historical.drop_day+1
            JOIN report_evidence.internal_reports r ON r."ResultId"=d."Id"
            JOIN scoped_evidence.projections p ON p.snapshot_id=d."SnapshotId"
                AND p.organization_version=r."OrganizationVersion"
            JOIN report_analysis.published_versions original ON original.run_id=historical.id
                AND original.manager_id=r."ManagerId" AND original.version_kind='as_reported'
                AND original.snapshot_id=rr.original_snapshot_id
                AND original.organization_version=r."OrganizationVersion"
                AND original.scope_id=r."ScopeId" AND original.policy_version=p.policy_version
                AND original.configuration_version=r."Evidence"#>>'{Versions,Configuration}'
            JOIN LATERAL (
                SELECT v.version_ref FROM report_analysis.published_versions v
                WHERE v.replay_id=run.replay_id AND v.report_day=d."ReportDay"
                    AND v.manager_id=r."ManagerId" AND v.run_id<>p_run
                    AND (v.version_ref=original.version_ref OR v.original_ref=original.version_ref)
                ORDER BY v.published_at DESC,v.version_ref DESC LIMIT 1
            ) previous ON true
            WHERE rr.run_id=p_run AND r."Candidate"->>'Id'=r."ReportId" AND r."Evidence"->>'Id'=r."EvidenceId"
            ORDER BY d."ReportDay",r."ManagerId"
        $body$;
        """);

    protected override void BuildTargetModel(ModelBuilder modelBuilder) =>
        ReportSchemaModel.BuildBaseline(modelBuilder);
}
