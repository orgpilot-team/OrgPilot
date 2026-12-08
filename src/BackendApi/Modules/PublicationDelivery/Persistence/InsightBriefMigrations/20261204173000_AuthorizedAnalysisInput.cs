using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261204173000_AuthorizedAnalysisInput")]
public sealed class AuthorizedAnalysisInput : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION report_analysis.store_analysis_input(p_job text, p_attempt int, p_token uuid,
            p_input jsonb, p_provenance jsonb, p_receipt uuid)
        RETURNS TABLE (input_json text, context_hash text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE j agent_jobs.jobs%ROWTYPE;
            prior report_analysis.input_contexts%ROWTYPE;
            provenance jsonb;
        BEGIN
            j := agent_jobs.current_attempt(p_job, p_attempt, p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeSignal'
                OR j.trusted_context->>'resource' IS DISTINCT FROM 'report-package'
                OR j.trusted_context->>'purpose' IS DISTINCT FROM 'monitor-performance'
                OR j.trusted_context->>'contract_version' IS DISTINCT FROM '1.0'
                OR j.trusted_context->>'prompt_version' IS DISTINCT FROM 'report-v1'
                OR jsonb_typeof(p_input) IS DISTINCT FROM 'object'
                OR p_input->>'schema_version' IS DISTINCT FROM '1.0'
                OR jsonb_typeof(p_provenance) IS DISTINCT FROM 'object'
                OR p_provenance ? 'authorization_receipt'
                OR NOT COALESCE(j.trusted_context->'evidence_refs' ? (p_provenance->>'report_id'), false)
                OR p_input#>>'{signal,signal_id}' IS DISTINCT FROM j.trusted_context->>'subject_ref'
                OR p_provenance->>'episode_id' IS DISTINCT FROM j.trusted_context->>'subject_ref'
                OR p_provenance->>'snapshot_id' IS DISTINCT FROM j.trusted_context->>'snapshot_id'
                OR p_provenance->>'scope_fingerprint' IS DISTINCT FROM j.trusted_context->>'scope_fingerprint'
                OR p_provenance->>'organization_version' IS DISTINCT FROM j.trusted_context->>'organization_version'
                OR p_provenance->>'policy_version' IS DISTINCT FROM j.trusted_context->>'policy_version'
                OR p_provenance->>'configuration_version' IS DISTINCT FROM j.trusted_context->>'configuration_version'
                OR NOT EXISTS (
                    SELECT 1 FROM scoped_evidence.read_receipts e
                    WHERE e.query_id = p_receipt AND e.agent_job_id = p_job AND e.agent_attempt_number = p_attempt
                        AND e.manager_id = j.trusted_context->>'actor_id'
                        AND e.snapshot_id = j.trusted_context->>'snapshot_id'
                        AND e.organization_version = j.trusted_context->>'organization_version'
                        AND e.policy_version = j.trusted_context->>'policy_version'
                        AND e.resource = 'report-package' AND e.purpose = 'monitor-performance'
                        AND e.scope_id = j.trusted_context->>'scope_id' AND e.outcome = 'available')
                OR NOT EXISTS (
                    SELECT 1 FROM report_evidence.internal_reports r
                    JOIN report_evidence.daily_results d ON d."Id" = r."ResultId"
                    JOIN signals.occurrences o ON o."ResultId" = d."Id"
                        AND o."EpisodeId" = p_provenance->>'episode_id'
                    WHERE r."ReportId" = p_provenance->>'report_id'
                        AND r."EvidenceId" = p_provenance->>'evidence_id'
                        AND r."ResultId" = p_provenance->>'result_id'
                        AND r."ManagerId" = j.trusted_context->>'actor_id'
                        AND r."ScopeId" = j.trusted_context->>'scope_id'
                        AND d."SnapshotId" = j.trusted_context->>'snapshot_id'
                        AND r."OrganizationVersion" = j.trusted_context->>'organization_version'
                        AND r."Evidence"#>>'{Versions,Configuration}' = j.trusted_context->>'configuration_version'
                        AND EXISTS (SELECT 1 FROM jsonb_array_elements(r."Candidate"->'Items') item
                            WHERE item->'EpisodeIds' ? o."EpisodeId")
                        AND o."ScopeId" = p_input#>>'{signal,entity_id}'
                        AND o."KpiId" = p_input#>>'{signal,kpi_id}'
                        AND o."OwnerId" = p_input#>>'{signal,owner_manager_id}'
                        AND o."Dimension" IS NOT DISTINCT FROM p_input#>>'{signal,dimension}'
                        AND o."ObservedOn" = (p_input#>>'{signal,observed_on}')::date
                        AND o."Kind" = p_input#>>'{signal,detection_reason}'
                        AND o."Severity" = CASE p_input#>>'{signal,severity}' WHEN 'warning' THEN 1 WHEN 'critical' THEN 2 END
                        AND EXISTS (
                            SELECT 1 FROM jsonb_array_elements(p_input->'evidence') entry
                            WHERE entry->>'id' = p_input#>>'{signal,value_ref}'
                                AND entry->>'kind' = 'metric'
                                AND entry#>>'{payload,query_id}' = o."QueryId"
                                AND (entry#>>'{payload,value}')::numeric = o."Value"))
                OR EXISTS (
                    SELECT 1 FROM jsonb_array_elements(p_input->'evidence') entry
                    WHERE entry->>'kind' = 'metric' AND entry#>>'{payload,query_id}' IS NOT NULL
                        AND NOT EXISTS (
                            SELECT 1 FROM kpi.query_runs q
                            JOIN kpi.definitions d ON d."Id" = q."DefinitionId"
                            JOIN kpi.query_points pnt ON pnt."QueryId" = q."Id"
                            WHERE q."Id" = entry#>>'{payload,query_id}'
                                AND q."SnapshotId" = j.trusted_context->>'snapshot_id'
                                AND q."DefinitionId" = entry#>>'{payload,definition_id}'
                                AND q."KpiId" = entry#>>'{payload,kpi_id}'
                                AND d."EntityId" = entry->>'entity_id'
                                AND pnt."Date" = (entry->>'period_start')::date
                                AND pnt."Dimension" IS NOT DISTINCT FROM entry#>>'{payload,dimension_value}'
                                AND pnt."Status" = 'available'
                                AND pnt."Value" = (entry#>>'{payload,value}')::numeric))
                THEN RETURN;
            END IF;

            SELECT i.* INTO prior FROM report_analysis.input_contexts i WHERE i.context_ref = j.input_context_ref;
            IF FOUND THEN
                -- Reauthorization produces a new receipt; never rewrite the original input or its provenance.
                IF prior.job_id = p_job AND prior.revision = 1 AND prior.input_json = p_input
                    AND (prior.provenance - 'authorization_receipt') = p_provenance
                    AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp() THEN
                    RETURN QUERY SELECT prior.input_json::text, prior.context_hash;
                END IF;
                RETURN;
            END IF;

            provenance := p_provenance || jsonb_build_object('authorization_receipt', p_receipt);
            IF j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp() THEN RETURN; END IF;
            INSERT INTO report_analysis.input_contexts AS i (context_ref, job_id, revision, input_json, provenance, context_hash)
            VALUES (j.input_context_ref, p_job, 1, p_input, provenance,
                encode(sha256(convert_to(jsonb_build_object('input', p_input, 'provenance', provenance)::text, 'UTF8')), 'hex'))
            RETURNING i.input_json::text, i.context_hash INTO input_json, context_hash;
            RETURN NEXT;
        END
        $function$;
        REVOKE ALL ON FUNCTION report_analysis.store_analysis_input(text,int,uuid,jsonb,jsonb,uuid) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.store_analysis_input(text,int,uuid,jsonb,jsonb,uuid) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_analysis.store_analysis_input(text,int,uuid,jsonb,jsonb,uuid);
        """);
}
