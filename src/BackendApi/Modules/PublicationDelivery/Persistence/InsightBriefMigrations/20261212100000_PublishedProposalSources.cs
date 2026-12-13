using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261212100000_PublishedProposalSources")]
public sealed class PublishedProposalSources : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("proposal_sources", "published_versions", "jsonb",
            schema: "report_analysis", nullable: true);

        migrationBuilder.Sql("""
            CREATE FUNCTION report_analysis.publish_report_with_proposal_sources(
                p_run text,p_report text,p_payload text,p_hash text,p_trace text,
                p_chart_json text,p_chart_hash text,p_options jsonb)
            RETURNS TABLE(version_ref text,payload_json text,content_hash text,trace_id text)
            LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
            AS $body$
            DECLARE
                source record;
                saved record;
                sources jsonb;
                matched int;
                matched_items int;
            BEGIN
                SELECT r.*,run.replay_id INTO source
                    FROM report_analysis.read_scheduled_reports(p_run) r
                    JOIN run_control.runs run ON run.id=p_run
                    WHERE r.report_id=p_report;
                IF NOT FOUND THEN
                    RAISE EXCEPTION 'No eligible canonical report' USING ERRCODE='22023';
                END IF;

                -- Use the publication lock and identity before checking for an existing row.
                PERFORM pg_advisory_xact_lock(hashtextextended(jsonb_build_array(
                    source.replay_id,source.report_day,source.manager_id)::text,0));
                IF EXISTS (SELECT 1 FROM report_analysis.published_versions v
                    WHERE v.replay_id=source.replay_id AND v.report_day=source.report_day
                        AND v.manager_id=source.manager_id AND v.snapshot_id=source.snapshot_id) THEN
                    RETURN QUERY SELECT * FROM report_analysis.publish_report_version(
                        p_run,p_report,NULL::text,p_payload,p_hash,p_trace,p_chart_json,p_chart_hash);
                    RETURN;
                END IF;

                IF jsonb_typeof(p_options) IS DISTINCT FROM 'array' THEN
                    RAISE EXCEPTION 'Invalid selected proposal sources' USING ERRCODE='22023';
                END IF;
                IF jsonb_array_length(p_options) NOT BETWEEN 1 AND 5 THEN
                    RAISE EXCEPTION 'Invalid selected proposal source count' USING ERRCODE='22023';
                END IF;

                SELECT count(*),count(DISTINCT selected."ItemId"),jsonb_agg(DISTINCT jsonb_build_object(
                    'BlockId',b.id,'OptionId',option.value->>'option_id','Receipt',receipt.receipt_id))
                INTO matched,matched_items,sources
                FROM agent_jobs.jobs writer
                CROSS JOIN LATERAL report_analysis.writer_insights(writer) insight
                JOIN report_analysis.analysis_blocks b ON b.id=insight.block_id
                JOIN report_analysis.validation_receipts receipt ON receipt.receipt_id=b.validation_receipt_ref
                    AND receipt.deterministic_pass AND receipt.semantic_status='pass'
                CROSS JOIN LATERAL jsonb_array_elements(insight.output_json::jsonb->'decision_options') option(value)
                JOIN jsonb_to_recordset(p_options) selected("ItemId" text,"BlockId" text,"OptionId" text)
                    ON selected."BlockId"=insight.block_id AND selected."OptionId"=option.value->>'option_id'
                JOIN LATERAL jsonb_array_elements(p_payload::jsonb->'items') item(value)
                    ON item.value->>'item_id'=selected."ItemId" AND item.value->'decision_card'=option.value
                WHERE writer.run_id=p_run AND writer.job_type='WriteManagerReport' AND writer.plan_sealed_at IS NOT NULL
                    AND writer.trusted_context->>'subject_ref'=p_report
                    AND writer.trusted_context->'evidence_refs'=jsonb_build_array(p_report)
                    AND writer.trusted_context->>'actor_id'=source.manager_id
                    AND writer.trusted_context->>'scope_id'=source.scope_id
                    AND writer.trusted_context->>'snapshot_id'=source.snapshot_id
                    AND writer.trusted_context->>'organization_version'=source.organization_version
                    AND writer.trusted_context->>'policy_version'=source.policy_version
                    AND writer.trusted_context->>'configuration_version'=source.configuration_version
                    AND writer.trusted_context->>'resource'='report-package'
                    AND writer.trusted_context->>'purpose'='monitor-performance'
                    AND writer.trusted_context->>'contract_version'='1.0';

                IF matched <> jsonb_array_length(p_options) OR matched_items <> matched THEN
                    RAISE EXCEPTION 'Selected proposal has no matching accepted writer insight' USING ERRCODE='22023';
                END IF;

                SELECT * INTO STRICT saved FROM report_analysis.publish_report_version(
                    p_run,p_report,NULL::text,p_payload,p_hash,p_trace,p_chart_json,p_chart_hash);

                -- Complete the new row in the same transaction that inserts it. Retries return above.
                UPDATE report_analysis.published_versions v SET proposal_sources=sources
                    WHERE v.version_ref=saved.version_ref;
                RETURN QUERY SELECT saved.version_ref,saved.payload_json,saved.content_hash,saved.trace_id;
            END
            $body$;

            CREATE FUNCTION report_analysis.read_scoped_published_version_with_proposal_sources(p_version text)
            RETURNS TABLE(payload_json text,content_hash text,chart_bundle_json text,chart_bundle_hash text,
                proposal_sources text)
            LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
            AS $body$
                SELECT scoped.*,v.proposal_sources::text
                FROM report_analysis.read_scoped_published_version(p_version) scoped
                JOIN report_analysis.published_versions v ON v.version_ref=p_version
            $body$;

            REVOKE ALL ON FUNCTION
                report_analysis.publish_report_with_proposal_sources(text,text,text,text,text,text,text,jsonb),
                report_analysis.read_scoped_published_version_with_proposal_sources(text) FROM PUBLIC;
            GRANT EXECUTE ON FUNCTION
                report_analysis.publish_report_with_proposal_sources(text,text,text,text,text,text,text,jsonb),
                report_analysis.read_scoped_published_version_with_proposal_sources(text) TO orgpilot_api;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP FUNCTION report_analysis.read_scoped_published_version_with_proposal_sources(text);
            DROP FUNCTION report_analysis.publish_report_with_proposal_sources(text,text,text,text,text,text,text,jsonb);
            """);
        migrationBuilder.DropColumn("proposal_sources", "published_versions", "report_analysis");
    }
}
