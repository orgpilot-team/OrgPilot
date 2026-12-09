using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations
{
    /// <inheritdoc />
    public partial class PublishedChartBundle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "chart_bundle_hash",
                schema: "report_analysis",
                table: "published_versions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "chart_bundle_json",
                schema: "report_analysis",
                table: "published_versions",
                type: "text",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "published_versions_chart_bundle_check",
                schema: "report_analysis",
                table: "published_versions",
                sql: "(chart_bundle_json IS NULL AND chart_bundle_hash IS NULL) OR (chart_bundle_json IS NOT NULL AND chart_bundle_hash IS NOT NULL AND jsonb_typeof(chart_bundle_json::jsonb) = 'object' AND chart_bundle_hash ~ '^[0-9a-f]{64}$')");
            // PostgreSQL-specific publication functions, preserving the prior signatures for compatibility.
            migrationBuilder.Sql("""
            CREATE FUNCTION report_analysis.publish_report_version(p_run text,p_report text,p_previous text,
                p_payload text,p_hash text,p_trace text,p_chart_json text,p_chart_hash text)
            RETURNS TABLE(version_ref text,payload_json text,content_hash text,trace_id text)
            LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
            AS $body$
            DECLARE
                source record;
                saved report_analysis.published_versions%ROWTYPE;
                prior report_analysis.published_versions%ROWTYPE;
                identity text;
                kind text;
            BEGIN
                SELECT r.*, run.replay_id INTO source
                    FROM report_analysis.read_scheduled_reports(p_run) r
                    JOIN run_control.runs run ON run.id = p_run
                    WHERE r.report_id = p_report;
                IF NOT FOUND THEN
                    RAISE EXCEPTION 'No eligible canonical report' USING ERRCODE = '22023';
                END IF;
                IF jsonb_typeof(p_payload::jsonb) IS DISTINCT FROM 'object'
                    OR p_payload::jsonb->>'manager_id' IS DISTINCT FROM source.manager_id
                    OR p_payload::jsonb->>'report_day' IS DISTINCT FROM source.report_day::text
                    OR encode(sha256(convert_to(p_payload,'UTF8')),'hex') IS DISTINCT FROM p_hash THEN
                    RAISE EXCEPTION 'Invalid publication identity or payload' USING ERRCODE = '22023';
                END IF;
                PERFORM pg_advisory_xact_lock(hashtextextended(jsonb_build_array(
                    source.replay_id,source.report_day,source.manager_id)::text,0));
                SELECT v.* INTO saved FROM report_analysis.published_versions v
                    WHERE v.replay_id = source.replay_id AND v.report_day = source.report_day
                        AND v.manager_id = source.manager_id AND v.snapshot_id = source.snapshot_id;
                IF FOUND THEN
                    IF saved.run_id IS DISTINCT FROM p_run OR saved.report_id IS DISTINCT FROM p_report
                        OR saved.predecessor_ref IS DISTINCT FROM p_previous
                        OR saved.content_hash IS DISTINCT FROM p_hash OR saved.payload_json IS DISTINCT FROM p_payload THEN
                        RAISE EXCEPTION 'Published report version cannot change' USING ERRCODE = '22023';
                    END IF;
                    RETURN QUERY SELECT saved.version_ref,saved.payload_json,saved.content_hash,saved.trace_id;
                    RETURN;
                END IF;
                IF clock_timestamp() >= source.due_at THEN
                    RAISE EXCEPTION 'Publication deadline expired' USING ERRCODE = '55000';
                END IF;
                kind := CASE WHEN p_previous IS NULL THEN 'as_reported' ELSE 'restated' END;
                IF p_previous IS NOT NULL THEN
                    SELECT v.* INTO prior FROM report_analysis.published_versions v WHERE v.version_ref = p_previous;
                    IF NOT FOUND OR prior.replay_id IS DISTINCT FROM source.replay_id
                        OR prior.report_day IS DISTINCT FROM source.report_day
                        OR prior.manager_id IS DISTINCT FROM source.manager_id
                        OR prior.scope_id IS DISTINCT FROM source.scope_id
                        OR prior.organization_version IS DISTINCT FROM source.organization_version
                        OR prior.snapshot_id = source.snapshot_id OR prior.content_hash = p_hash
                        OR EXISTS (SELECT 1 FROM report_analysis.published_versions v
                            WHERE v.predecessor_ref = p_previous) THEN
                        RAISE EXCEPTION 'Invalid restatement predecessor' USING ERRCODE = '22023';
                    END IF;
                END IF;
                identity := 'report-version/' || p_report;
                -- Optional chart projection was independently validated by Backend.
                -- A retry returns the original immutable version and cannot replace the chart section.
                IF p_chart_json IS NULL OR p_chart_hash IS NULL OR
                    encode(sha256(convert_to(p_chart_json,'UTF8')),'hex') IS DISTINCT FROM p_chart_hash
                THEN p_chart_json := NULL; p_chart_hash := NULL; END IF;
                INSERT INTO report_analysis.published_versions(version_ref,replay_id,run_id,report_id,
                    report_day,manager_id,scope_id,snapshot_id,organization_version,policy_version,
                    configuration_version,version_kind,predecessor_ref,validation_receipt_ref,payload_json,
                    content_hash,trace_id,chart_bundle_json,chart_bundle_hash)
                VALUES(identity,source.replay_id,p_run,p_report,source.report_day,source.manager_id,
                    source.scope_id,source.snapshot_id,source.organization_version,source.policy_version,
                    source.configuration_version,kind,p_previous,identity||'/validation',p_payload,p_hash,p_trace,p_chart_json,p_chart_hash)
                RETURNING * INTO saved;
                RETURN QUERY SELECT saved.version_ref,saved.payload_json,saved.content_hash,saved.trace_id;
            END
            $body$;
    
            CREATE FUNCTION report_analysis.publish_restated_report(p_run text,p_report text,p_previous text,
                p_payload text,p_hash text,p_trace text,p_chart_json text,p_chart_hash text)
            RETURNS TABLE(version_ref text,payload_json text,content_hash text,trace_id text)
            LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp
            AS $body$
            DECLARE
                source record;
                saved report_analysis.published_versions%ROWTYPE;
                identity text;
            BEGIN
                SELECT r.*,run.replay_id INTO source FROM report_analysis.read_restatement_reports(p_run) r
                    JOIN run_control.runs run ON run.id=p_run WHERE r.report_id=p_report;
                IF NOT FOUND OR source.previous_ref IS DISTINCT FROM p_previous
                    OR p_payload::jsonb->>'manager_id' IS DISTINCT FROM source.manager_id
                    OR p_payload::jsonb->>'report_day' IS DISTINCT FROM source.report_day::text
                    OR encode(sha256(convert_to(p_payload,'UTF8')),'hex') IS DISTINCT FROM p_hash THEN
                    RAISE EXCEPTION 'Invalid historical publication' USING ERRCODE='22023';
                END IF;
                PERFORM pg_advisory_xact_lock(hashtextextended(jsonb_build_array(
                    source.replay_id,source.report_day,source.manager_id)::text,0));
                identity := 'report-version/' || p_report;
                SELECT v.* INTO saved FROM report_analysis.published_versions v WHERE v.version_ref=identity;
                IF FOUND THEN
                    IF saved.run_id IS DISTINCT FROM p_run OR saved.payload_json IS DISTINCT FROM p_payload
                        OR saved.content_hash IS DISTINCT FROM p_hash OR saved.predecessor_ref IS DISTINCT FROM p_previous THEN
                        RAISE EXCEPTION 'Restated version is immutable' USING ERRCODE='22023';
                    END IF;
                    RETURN QUERY SELECT saved.version_ref,saved.payload_json,saved.content_hash,saved.trace_id;
                    RETURN;
                END IF;
                IF clock_timestamp() >= source.due_at OR EXISTS(
                    SELECT 1 FROM report_analysis.published_versions v WHERE v.predecessor_ref=p_previous) THEN
                    RAISE EXCEPTION 'Restatement deadline or predecessor is invalid' USING ERRCODE='55000';
                END IF;
                -- Optional chart projection was independently validated by Backend.
                -- A retry returns the original immutable version and cannot replace the chart section.
                IF p_chart_json IS NULL OR p_chart_hash IS NULL OR
                    encode(sha256(convert_to(p_chart_json,'UTF8')),'hex') IS DISTINCT FROM p_chart_hash
                THEN p_chart_json := NULL; p_chart_hash := NULL; END IF;
                INSERT INTO report_analysis.published_versions(version_ref,replay_id,run_id,report_id,
                    report_day,manager_id,scope_id,snapshot_id,organization_version,policy_version,
                    configuration_version,version_kind,predecessor_ref,original_ref,restatement_reason,
                    validation_receipt_ref,payload_json,content_hash,trace_id,chart_bundle_json,chart_bundle_hash)
                VALUES(identity,source.replay_id,p_run,p_report,source.report_day,source.manager_id,
                    source.scope_id,source.snapshot_id,source.organization_version,source.policy_version,
                    source.configuration_version,'restated',p_previous,source.original_ref,source.reason,
                    identity||'/validation',p_payload,p_hash,p_trace,p_chart_json,p_chart_hash)
                RETURNING * INTO saved;
                RETURN QUERY SELECT saved.version_ref,saved.payload_json,saved.content_hash,saved.trace_id;
            END
            $body$;
    
            REVOKE ALL ON FUNCTION report_analysis.publish_report_version(text,text,text,text,text,text,text,text),
                report_analysis.publish_restated_report(text,text,text,text,text,text,text,text) FROM PUBLIC;
            GRANT EXECUTE ON FUNCTION report_analysis.publish_report_version(text,text,text,text,text,text,text,text),
                report_analysis.publish_restated_report(text,text,text,text,text,text,text,text) TO orgpilot_api;
            """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP FUNCTION report_analysis.publish_restated_report(text,text,text,text,text,text,text,text);
                DROP FUNCTION report_analysis.publish_report_version(text,text,text,text,text,text,text,text);
                """);

            migrationBuilder.DropCheckConstraint(
                name: "published_versions_chart_bundle_check",
                schema: "report_analysis",
                table: "published_versions");

            migrationBuilder.DropColumn(
                name: "chart_bundle_hash",
                schema: "report_analysis",
                table: "published_versions");

            migrationBuilder.DropColumn(
                name: "chart_bundle_json",
                schema: "report_analysis",
                table: "published_versions");
        }
    }
}
