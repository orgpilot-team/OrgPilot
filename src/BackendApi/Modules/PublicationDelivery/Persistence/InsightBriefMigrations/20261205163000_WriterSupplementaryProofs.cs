using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261205163000_WriterSupplementaryProofs")]
public sealed class WriterSupplementaryProofs : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION report_analysis.writer_metric_proofs(p_block text)
        RETURNS jsonb LANGUAGE sql STABLE SET search_path = pg_catalog, pg_temp
        AS $body$
            SELECT coalesce(jsonb_agg(e.value ORDER BY e.value->>'id'),'[]'::jsonb)
            FROM report_analysis.analysis_blocks b
            JOIN report_analysis.input_contexts i ON i.job_id = b.agent_job_ref AND i.context_ref = b.input_context_ref
            CROSS JOIN LATERAL jsonb_array_elements(i.input_json->'evidence') e(value)
            WHERE b.id = p_block AND e.value->>'kind' = 'metric'
                AND e.value#>>'{payload,query_id}' IS NOT NULL
                AND e.value#>>'{payload,measure}' = e.value#>>'{payload,kpi_id}'
        $body$;

        CREATE FUNCTION report_analysis.read_writer_metric_proofs(p_job text,p_attempt int,p_token uuid,p_receipt uuid)
        RETURNS TABLE(block_id text, metrics jsonb)
        LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
            SELECT w.block_id, report_analysis.writer_metric_proofs(w.block_id)
            FROM report_analysis.read_writer_insights(p_job,p_attempt,p_token,p_receipt) w
        $body$;

        CREATE FUNCTION report_analysis.read_scheduled_metric_proofs(p_run text,p_job text)
        RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
            SELECT coalesce(jsonb_object_agg(i.value->>'block_id',
                report_analysis.writer_metric_proofs(i.value->>'block_id')),'{}'::jsonb)
            FROM report_analysis.read_scheduled_writer(p_run,p_job) w
            CROSS JOIN LATERAL jsonb_array_elements(w.insights::jsonb) i(value)
        $body$;

        REVOKE ALL ON FUNCTION report_analysis.writer_metric_proofs(text),
            report_analysis.read_writer_metric_proofs(text,int,uuid,uuid),
            report_analysis.read_scheduled_metric_proofs(text,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.read_writer_metric_proofs(text,int,uuid,uuid),
            report_analysis.read_scheduled_metric_proofs(text,text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_analysis.read_scheduled_metric_proofs(text,text);
        DROP FUNCTION report_analysis.read_writer_metric_proofs(text,int,uuid,uuid);
        DROP FUNCTION report_analysis.writer_metric_proofs(text);
        """);
}
