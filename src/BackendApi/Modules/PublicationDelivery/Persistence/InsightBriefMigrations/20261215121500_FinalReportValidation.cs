using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261215121500_FinalReportValidation")]
public sealed class FinalReportValidation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- These receipts record Backend validation of the final artifact. Candidate
        -- acceptance has its own attempt-bound ledger. Earlier publications have no final proof.
        ALTER TABLE report_analysis.published_versions ADD CONSTRAINT published_versions_final_validation_binding
            UNIQUE (version_ref,validation_receipt_ref,content_hash);
        CREATE TABLE report_analysis.publication_validation_receipts (
            receipt_id text PRIMARY KEY,
            version_ref text NOT NULL UNIQUE,
            content_hash text NOT NULL,
            evidence_id text NOT NULL CHECK (btrim(evidence_id) <> ''),
            validator_version text NOT NULL CHECK (btrim(validator_version) <> ''),
            publication_reason text NOT NULL CHECK (publication_reason IN ('scheduled','publication-deadline-expired')),
            validated_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            CONSTRAINT publication_validation_version_fkey FOREIGN KEY (version_ref,receipt_id,content_hash)
                REFERENCES report_analysis.published_versions(version_ref,validation_receipt_ref,content_hash)
        );
        REVOKE ALL ON report_analysis.publication_validation_receipts
            FROM PUBLIC,orgpilot_api,orgpilot_agent_runtime,orgpilot_worker;

        CREATE FUNCTION report_analysis.read_existing_recovery_version(p_run text,p_report text)
        RETURNS TABLE(version_ref text,payload_json text,content_hash text,trace_id text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
            SELECT v.version_ref,v.payload_json,v.content_hash,v.trace_id
            FROM report_analysis.published_versions v
            JOIN run_control.runs run ON run.id=v.run_id AND run.replay_id=v.replay_id
            WHERE v.run_id=p_run AND v.report_id=p_report AND run.state='succeeded'
                AND run.due_at <= statement_timestamp()
        $body$;

        CREATE FUNCTION report_analysis.commit_validated_report(p_run text,p_report text,p_previous text,
            p_payload text,p_hash text,p_trace text,p_chart_json text,p_chart_hash text,
            p_options jsonb,p_validation jsonb,p_recovery boolean)
        RETURNS TABLE(version_ref text,payload_json text,content_hash text,trace_id text)
        LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE
            source record;
            saved record;
            replay text;
            evidence text;
            locked_day int;
            locked_manager text;
            sources jsonb;
            matched int;
            matched_items int;
        BEGIN
            SELECT r.replay_id INTO STRICT replay FROM run_control.runs r
                WHERE r.id=p_run AND r.state='succeeded';
            SELECT r.report_day,r.manager_id INTO locked_day,locked_manager
            FROM (
                SELECT s.report_day,s.manager_id FROM report_analysis.read_scheduled_reports(p_run) s
                    WHERE p_previous IS NULL AND s.report_id=p_report
                UNION ALL
                SELECT s.report_day,s.manager_id FROM report_analysis.read_restatement_reports(p_run) s
                    WHERE p_previous IS NOT NULL AND s.report_id=p_report
            ) r;
            IF NOT FOUND THEN
                RAISE EXCEPTION 'No eligible canonical publication source' USING ERRCODE='22023';
            END IF;
            PERFORM pg_advisory_xact_lock(hashtextextended(jsonb_build_array(replay,locked_day,locked_manager)::text,0));

            -- Re-resolve the predecessor after taking the shared publication lock.
            SELECT r.* INTO source FROM (
                SELECT s.*,NULL::text AS previous_ref,NULL::text AS original_ref,NULL::text AS reason
                    FROM report_analysis.read_scheduled_reports(p_run) s WHERE p_previous IS NULL
                UNION ALL
                SELECT s.* FROM report_analysis.read_restatement_reports(p_run) s WHERE p_previous IS NOT NULL
            ) r WHERE r.report_id=p_report;
            IF NOT FOUND OR source.previous_ref IS DISTINCT FROM p_previous
                OR source.report_day IS DISTINCT FROM locked_day OR source.manager_id IS DISTINCT FROM locked_manager
                OR jsonb_typeof(p_payload::jsonb) IS DISTINCT FROM 'object'
                OR p_payload::jsonb->>'manager_id' IS DISTINCT FROM source.manager_id
                OR p_payload::jsonb->>'report_day' IS DISTINCT FROM source.report_day::text
                OR encode(sha256(convert_to(p_payload,'UTF8')),'hex') IS DISTINCT FROM p_hash
                OR jsonb_typeof(p_validation) IS DISTINCT FROM 'object'
                OR p_validation->>'snapshot_id' IS DISTINCT FROM source.snapshot_id
                OR p_validation->>'actor_id' IS DISTINCT FROM source.manager_id
                OR p_validation->>'scope_id' IS DISTINCT FROM source.scope_id
                OR p_validation->>'organization_version' IS DISTINCT FROM source.organization_version
                OR p_validation->>'policy_version' IS DISTINCT FROM source.policy_version
                OR p_validation->>'configuration_version' IS DISTINCT FROM source.configuration_version
                OR p_validation->>'report_day' IS DISTINCT FROM source.report_day::text
                OR p_validation->>'validator_version' IS DISTINCT FROM 'formal-brief-v1' THEN
                RAISE EXCEPTION 'Invalid final report validation binding' USING ERRCODE='22023';
            END IF;
            SELECT i."EvidenceId" INTO evidence
                FROM report_evidence.internal_reports i
                JOIN report_evidence.daily_results d ON d."Id"=i."ResultId"
                WHERE i."ReportId"=p_report AND d."SnapshotId"=source.snapshot_id
                    AND i."ManagerId"=source.manager_id AND i."ScopeId"=source.scope_id
                    AND i."EvidenceId"=p_validation->>'evidence_id';
            IF NOT FOUND THEN
                RAISE EXCEPTION 'Final validation did not use the pinned report evidence' USING ERRCODE='22023';
            END IF;
            IF p_recovery AND source.due_at > statement_timestamp() THEN
                RAISE EXCEPTION 'Publication deadline has not expired' USING ERRCODE='55000';
            END IF;

            SELECT v.* INTO saved FROM report_analysis.published_versions v
                WHERE v.replay_id=replay AND v.report_day=source.report_day AND v.manager_id=source.manager_id
                    AND v.snapshot_id=source.snapshot_id;
            IF FOUND THEN
                IF (saved.run_id,saved.report_id,saved.predecessor_ref) IS DISTINCT FROM (p_run,p_report,p_previous)
                    OR (NOT p_recovery AND saved.content_hash IS DISTINCT FROM p_hash) THEN
                    RAISE EXCEPTION 'Published report version cannot change' USING ERRCODE='22023';
                END IF;
                -- An existing version is returned with its original proof, if one exists.
                RETURN QUERY SELECT saved.version_ref,saved.payload_json,saved.content_hash,saved.trace_id;
                RETURN;
            END IF;

            IF p_options IS NOT NULL THEN
                IF p_previous IS NOT NULL OR jsonb_typeof(p_options) IS DISTINCT FROM 'array' THEN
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
            END IF;

            IF p_recovery THEN
                SELECT * INTO STRICT saved FROM report_analysis.recover_report_version(
                    p_run,p_report,p_previous,p_payload,p_hash,p_trace,p_chart_json,p_chart_hash);
            ELSIF p_previous IS NULL THEN
                SELECT * INTO STRICT saved FROM report_analysis.publish_report_version(
                    p_run,p_report,NULL::text,p_payload,p_hash,p_trace,p_chart_json,p_chart_hash);
            ELSE
                SELECT * INTO STRICT saved FROM report_analysis.publish_restated_report(
                    p_run,p_report,p_previous,p_payload,p_hash,p_trace,p_chart_json,p_chart_hash);
            END IF;

            IF sources IS NOT NULL THEN
                UPDATE report_analysis.published_versions v SET proposal_sources=sources WHERE v.version_ref=saved.version_ref;
            END IF;
            INSERT INTO report_analysis.publication_validation_receipts
                (receipt_id,version_ref,content_hash,evidence_id,validator_version,publication_reason)
            SELECT v.validation_receipt_ref,v.version_ref,v.content_hash,evidence,p_validation->>'validator_version',
                CASE WHEN p_recovery THEN 'publication-deadline-expired' ELSE 'scheduled' END
            FROM report_analysis.published_versions v WHERE v.version_ref=saved.version_ref;
            RETURN QUERY SELECT saved.version_ref,saved.payload_json,saved.content_hash,saved.trace_id;
        END
        $body$;

        CREATE FUNCTION report_analysis.publish_validated_report(p_run text,p_report text,p_previous text,
            p_payload text,p_hash text,p_trace text,p_chart_json text,p_chart_hash text,p_options jsonb,p_validation jsonb)
        RETURNS TABLE(version_ref text,payload_json text,content_hash text,trace_id text)
        LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
            SELECT * FROM report_analysis.commit_validated_report(p_run,p_report,p_previous,p_payload,p_hash,p_trace,
                p_chart_json,p_chart_hash,p_options,p_validation,false)
        $body$;

        CREATE FUNCTION report_analysis.recover_validated_report(p_run text,p_report text,p_previous text,
            p_payload text,p_hash text,p_trace text,p_chart_json text,p_chart_hash text,p_options jsonb,p_validation jsonb)
        RETURNS TABLE(version_ref text,payload_json text,content_hash text,trace_id text)
        LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
            SELECT * FROM report_analysis.commit_validated_report(p_run,p_report,p_previous,p_payload,p_hash,p_trace,
                p_chart_json,p_chart_hash,p_options,p_validation,true)
        $body$;

        REVOKE ALL ON FUNCTION report_analysis.publish_report_version(text,text,text,text,text,text),
            report_analysis.publish_report_version(text,text,text,text,text,text,text,text),
            report_analysis.publish_restated_report(text,text,text,text,text,text),
            report_analysis.publish_restated_report(text,text,text,text,text,text,text,text),
            report_analysis.publish_report_with_proposal_sources(text,text,text,text,text,text,text,jsonb),
            report_analysis.recover_report_version(text,text,text,text,text,text,text,text),
            report_analysis.read_existing_recovery_version(text,text),
            report_analysis.commit_validated_report(text,text,text,text,text,text,text,text,jsonb,jsonb,boolean),
            report_analysis.publish_validated_report(text,text,text,text,text,text,text,text,jsonb,jsonb),
            report_analysis.recover_validated_report(text,text,text,text,text,text,text,text,jsonb,jsonb)
            FROM PUBLIC,orgpilot_api,orgpilot_agent_runtime,orgpilot_worker;
        GRANT EXECUTE ON FUNCTION report_analysis.publish_validated_report(text,text,text,text,text,text,text,text,jsonb,jsonb)
            TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_analysis.recover_validated_report(text,text,text,text,text,text,text,text,jsonb,jsonb);
        DROP FUNCTION report_analysis.publish_validated_report(text,text,text,text,text,text,text,text,jsonb,jsonb);
        DROP FUNCTION report_analysis.commit_validated_report(text,text,text,text,text,text,text,text,jsonb,jsonb,boolean);
        DROP FUNCTION report_analysis.read_existing_recovery_version(text,text);
        DROP TABLE report_analysis.publication_validation_receipts;
        ALTER TABLE report_analysis.published_versions DROP CONSTRAINT published_versions_final_validation_binding;
        GRANT EXECUTE ON FUNCTION report_analysis.publish_report_version(text,text,text,text,text,text),
            report_analysis.publish_report_version(text,text,text,text,text,text,text,text),
            report_analysis.publish_restated_report(text,text,text,text,text,text),
            report_analysis.publish_restated_report(text,text,text,text,text,text,text,text),
            report_analysis.publish_report_with_proposal_sources(text,text,text,text,text,text,text,jsonb) TO orgpilot_api;
        """);
}
