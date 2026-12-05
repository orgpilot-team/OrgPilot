using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261205143000_SubmissionExportReceipts")]
public sealed class SubmissionExportReceipts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE SCHEMA submission;
        REVOKE ALL ON SCHEMA submission FROM PUBLIC;

        CREATE TABLE submission.export_receipts (
            relative_path text PRIMARY KEY
                CHECK (relative_path ~ '^(briefs/day_[0-9]{3,}/[^/]+|qa/[^/]+)\.json$'),
            artifact_ref text NOT NULL CHECK (btrim(artifact_ref) <> ''),
            content_hash text NOT NULL CHECK (content_hash ~ '^[0-9a-f]{64}$'),
            trace_id text NOT NULL CHECK (btrim(trace_id) <> ''),
            exported_at timestamptz
        );

        -- A reservation identifies the immutable artifact even if the Backend stops between rename and completion.
        CREATE FUNCTION submission.reserve_export(p_path text, p_artifact text, p_hash text, p_trace text)
        RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        BEGIN
            INSERT INTO submission.export_receipts(relative_path,artifact_ref,content_hash,trace_id)
            VALUES (p_path,p_artifact,p_hash,p_trace) ON CONFLICT (relative_path) DO NOTHING;

            RETURN EXISTS (SELECT 1 FROM submission.export_receipts e WHERE e.relative_path = p_path
                AND e.artifact_ref = p_artifact AND e.content_hash = p_hash);
        END
        $body$;

        CREATE FUNCTION submission.complete_export(p_path text, p_artifact text, p_hash text)
        RETURNS TABLE(trace_id text, exported_at timestamptz)
        LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
            UPDATE submission.export_receipts e SET exported_at = coalesce(e.exported_at,clock_timestamp())
            WHERE e.relative_path = p_path AND e.artifact_ref = p_artifact AND e.content_hash = p_hash
            RETURNING e.trace_id,e.exported_at
        $body$;

        REVOKE ALL ON TABLE submission.export_receipts FROM PUBLIC;
        REVOKE ALL ON FUNCTION submission.reserve_export(text,text,text,text),
            submission.complete_export(text,text,text) FROM PUBLIC;
        GRANT USAGE ON SCHEMA submission TO orgpilot_api;
        GRANT EXECUTE ON FUNCTION submission.reserve_export(text,text,text,text),
            submission.complete_export(text,text,text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION submission.complete_export(text,text,text);
        DROP FUNCTION submission.reserve_export(text,text,text,text);
        DROP TABLE submission.export_receipts;
        DROP SCHEMA submission;
        """);
}
