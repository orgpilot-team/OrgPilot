using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261208154500_ProductReportReads")]
public sealed class ProductReportReads : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- The current report-package grant permits metadata only for the same recipient,
        -- scope, organization and access policy. The Backend must additionally authorize
        -- the actual historical snapshot before the separate immutable-content read.
        CREATE FUNCTION report_analysis.read_product_report_versions(p_version text,p_before text,p_limit int)
        RETURNS TABLE(version_ref text,report_id text,report_day int,data_through date,scope_id text,
            snapshot_id text,organization_version text,policy_version text,version_kind text,
            predecessor_ref text,original_ref text,restatement_reason text,published_at timestamptz)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            WITH granted AS (
                SELECT g.manager_id,g.scope_id,g.organization_version,g.policy_version
                FROM scoped_evidence.request_grants g
                JOIN scoped_evidence.projections pinned ON pinned.snapshot_id=g.snapshot_id
                    AND pinned.organization_version=g.organization_version AND pinned.policy_version=g.policy_version
                WHERE g.backend_pid=pg_backend_pid() AND g.transaction_id=pg_current_xact_id_if_assigned()
                    AND g.resource='report-package' AND g.purpose='monitor-performance'
            ), eligible AS (
                SELECT v.*,p.cutoff FROM report_analysis.published_versions v
                JOIN granted g ON g.manager_id=v.manager_id AND g.scope_id=v.scope_id
                    AND g.organization_version=v.organization_version AND g.policy_version=v.policy_version
                JOIN scoped_evidence.projections p ON p.snapshot_id=v.snapshot_id
                    AND p.organization_version=v.organization_version AND p.policy_version=v.policy_version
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

        CREATE FUNCTION report_analysis.read_scoped_published_version(p_version text)
        RETURNS TABLE(payload_json text,content_hash text,chart_bundle_json text,chart_bundle_hash text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            SELECT v.payload_json,v.content_hash,
                CASE WHEN encode(sha256(convert_to(v.chart_bundle_json,'UTF8')),'hex')=v.chart_bundle_hash
                    THEN v.chart_bundle_json END,
                CASE WHEN encode(sha256(convert_to(v.chart_bundle_json,'UTF8')),'hex')=v.chart_bundle_hash
                    THEN v.chart_bundle_hash END
            FROM report_analysis.published_versions v
            JOIN scoped_evidence.request_grants g ON g.backend_pid=pg_backend_pid()
                AND g.transaction_id=pg_current_xact_id_if_assigned()
                AND g.manager_id=v.manager_id AND g.scope_id=v.scope_id
                AND g.snapshot_id=v.snapshot_id AND g.organization_version=v.organization_version
                AND g.policy_version=v.policy_version
                AND g.resource='report-package' AND g.purpose='monitor-performance'
            WHERE v.version_ref=p_version AND v.version_ref='report-version/'||v.report_id
                AND encode(sha256(convert_to(v.payload_json,'UTF8')),'hex')=v.content_hash
                AND EXISTS (SELECT 1 FROM report_evidence.read_scoped_report(v.report_id))
        $body$;
        REVOKE ALL ON FUNCTION report_analysis.read_product_report_versions(text,text,int),
            report_analysis.read_scoped_published_version(text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.read_product_report_versions(text,text,int),
            report_analysis.read_scoped_published_version(text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_analysis.read_scoped_published_version(text);
        DROP FUNCTION report_analysis.read_product_report_versions(text,text,int);
        """);
}
