using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261207170000_ReportPublicationVersions")]
public sealed class ReportPublicationVersions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE report_analysis.published_versions (
            version_ref text PRIMARY KEY,
            replay_id text NOT NULL,
            run_id text NOT NULL REFERENCES run_control.runs(id),
            report_id text NOT NULL,
            report_day int NOT NULL CHECK (report_day > 0),
            manager_id text NOT NULL,
            scope_id text NOT NULL,
            snapshot_id text NOT NULL,
            organization_version text NOT NULL,
            policy_version text NOT NULL,
            configuration_version text NOT NULL,
            version_kind text NOT NULL CHECK (version_kind IN ('as_reported','restated')),
            predecessor_ref text REFERENCES report_analysis.published_versions(version_ref),
            validation_receipt_ref text NOT NULL UNIQUE,
            payload_json text NOT NULL CHECK (jsonb_typeof(payload_json::jsonb) = 'object'),
            content_hash text NOT NULL CHECK (content_hash ~ '^[0-9a-f]{64}$'),
            trace_id text NOT NULL CHECK (trace_id ~ '^[0-9a-f]{32}$'),
            published_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            UNIQUE(replay_id,report_day,manager_id,snapshot_id),
            CHECK ((version_kind = 'as_reported') = (predecessor_ref IS NULL))
        );
        CREATE UNIQUE INDEX one_original_report_version
            ON report_analysis.published_versions(replay_id,report_day,manager_id)
            WHERE version_kind = 'as_reported';
        REVOKE ALL ON report_analysis.published_versions FROM PUBLIC, orgpilot_api, orgpilot_agent_runtime;

        -- The trusted Backend supplies the final schema/number-validated payload,
        -- after reauthorizing the recipient and canonical evidence.
        CREATE FUNCTION report_analysis.publish_report_version(p_run text,p_report text,p_previous text,
            p_payload text,p_hash text,p_trace text)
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
            INSERT INTO report_analysis.published_versions(version_ref,replay_id,run_id,report_id,
                report_day,manager_id,scope_id,snapshot_id,organization_version,policy_version,
                configuration_version,version_kind,predecessor_ref,validation_receipt_ref,payload_json,
                content_hash,trace_id)
            VALUES(identity,source.replay_id,p_run,p_report,source.report_day,source.manager_id,
                source.scope_id,source.snapshot_id,source.organization_version,source.policy_version,
                source.configuration_version,kind,p_previous,identity||'/validation',p_payload,p_hash,p_trace)
            RETURNING * INTO saved;
            RETURN QUERY SELECT saved.version_ref,saved.payload_json,saved.content_hash,saved.trace_id;
        END
        $body$;

        CREATE FUNCTION report_analysis.read_published_report(p_run text,p_report text)
        RETURNS TABLE(version_ref text,payload_json text,content_hash text,trace_id text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
            SELECT v.version_ref,v.payload_json,v.content_hash,v.trace_id
            FROM report_analysis.published_versions v
            JOIN report_analysis.read_scheduled_reports(p_run) r ON r.report_id = v.report_id
                AND r.manager_id = v.manager_id AND r.snapshot_id = v.snapshot_id
            WHERE v.run_id = p_run AND v.report_id = p_report AND v.version_kind = 'as_reported'
        $body$;
        REVOKE ALL ON FUNCTION report_analysis.publish_report_version(text,text,text,text,text,text),
            report_analysis.read_published_report(text,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.publish_report_version(text,text,text,text,text,text),
            report_analysis.read_published_report(text,text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_analysis.read_published_report(text,text);
        DROP FUNCTION report_analysis.publish_report_version(text,text,text,text,text,text);
        DROP TABLE report_analysis.published_versions;
        """);
}
