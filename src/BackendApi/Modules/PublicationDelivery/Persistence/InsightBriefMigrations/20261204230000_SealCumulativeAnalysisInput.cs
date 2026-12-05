using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261204230000_SealCumulativeAnalysisInput")]
public sealed class SealCumulativeAnalysisInput : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION report_analysis.seal_cumulative_input(p_job text,p_attempt int,p_token uuid,
            p_report text,p_base_hash text,p_authorization uuid,p_input jsonb,p_provenance jsonb,p_proofs jsonb)
        RETURNS TABLE(context_ref text,input_json text,context_hash text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE
            j agent_jobs.jobs%ROWTYPE;
            initial report_analysis.input_contexts%ROWTYPE;
            prior report_analysis.input_contexts%ROWTYPE;
            request_ids jsonb;
            additional_evidence jsonb;
            witnesses jsonb;
            provenance jsonb;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeSignal'
                OR jsonb_typeof(p_proofs) IS DISTINCT FROM 'object'
                OR NOT EXISTS (
                    SELECT 1 FROM scoped_evidence.read_receipts e
                    WHERE e.query_id = p_authorization AND e.agent_job_id = p_job
                        AND e.agent_attempt_number = p_attempt AND e.manager_id = j.trusted_context->>'actor_id'
                        AND e.snapshot_id = j.trusted_context->>'snapshot_id'
                        AND e.organization_version = j.trusted_context->>'organization_version'
                        AND e.policy_version = j.trusted_context->>'policy_version'
                        AND e.scope_id = j.trusted_context->>'scope_id'
                        AND e.resource = 'report-package' AND e.purpose = 'monitor-performance'
                        AND e.outcome = 'available') THEN RETURN; END IF;
            SELECT i.* INTO initial FROM report_analysis.input_contexts i
                WHERE i.job_id = p_job AND i.context_ref = j.input_context_ref AND i.revision = 1
                    AND i.context_hash = p_base_hash AND i.provenance->>'report_id' = p_report;
            IF NOT FOUND THEN RETURN; END IF;

            -- Under the existing job lock, all admitted requests must have
            -- settled. Fresh receipts must prove the same actual scoped reads.
            IF EXISTS (
                SELECT 1 FROM report_analysis.evidence_requests a
                LEFT JOIN report_analysis.evidence_request_results r ON r.request_id = a.request_id AND r.job_id = a.job_id
                LEFT JOIN scoped_evidence.read_receipts old ON old.query_id = r.read_receipt
                WHERE a.job_id = p_job AND (
                    a.input_context_ref <> j.input_context_ref OR r.request_id IS NULL
                    OR NOT (p_proofs ? a.request_id)
                    OR (r.read_receipt IS NULL AND p_proofs->a.request_id IS DISTINCT FROM 'null'::jsonb)
                    OR (r.read_receipt IS NOT NULL AND NOT EXISTS (
                        SELECT 1 FROM scoped_evidence.read_receipts e
                        WHERE e.query_id::text = p_proofs->>a.request_id
                            AND e.agent_job_id = p_job AND e.agent_attempt_number = p_attempt
                            AND e.manager_id = j.trusted_context->>'actor_id'
                            AND e.snapshot_id = j.trusted_context->>'snapshot_id'
                            AND e.organization_version = j.trusted_context->>'organization_version'
                            AND e.policy_version = j.trusted_context->>'policy_version'
                            AND e.resource = old.resource AND e.purpose = old.purpose AND e.scope_id = old.scope_id
                            AND e.measure IS NOT DISTINCT FROM old.measure AND e.outcome = old.outcome
                            AND e.result_hash = old.result_hash AND e.result_hash = r.provenance->>'read_result_hash'))))
                OR (SELECT count(*) FROM jsonb_object_keys(p_proofs)) <>
                    (SELECT count(*) FROM report_analysis.evidence_requests a WHERE a.job_id = p_job)
                THEN RETURN; END IF;

            SELECT coalesce(jsonb_agg(a.request_id ORDER BY a.ordinal),'[]'::jsonb) INTO request_ids
                FROM report_analysis.evidence_requests a WHERE a.job_id = p_job;
            SELECT coalesce(jsonb_agg(e.value ORDER BY a.ordinal,e.position),'[]'::jsonb) INTO additional_evidence
                FROM report_analysis.evidence_requests a
                JOIN report_analysis.evidence_request_results r ON r.request_id = a.request_id AND r.job_id = a.job_id
                CROSS JOIN LATERAL jsonb_array_elements(r.result_json->'evidence') WITH ORDINALITY e(value,position)
                WHERE a.job_id = p_job;
            WITH sources AS (
                SELECT e.key,e.value FROM jsonb_each(initial.provenance->'witness_identities') e
                UNION ALL
                SELECT e.key,e.value FROM report_analysis.evidence_request_results r
                    CROSS JOIN LATERAL jsonb_each(r.provenance->'witness_identities') e
                    WHERE r.job_id = p_job
            ), consistent AS (
                SELECT key,min(value::text)::jsonb AS value FROM sources
                    GROUP BY key HAVING count(DISTINCT value) = 1
            )
            SELECT coalesce(jsonb_object_agg(key,value),'{}'::jsonb) INTO witnesses FROM consistent;
            IF p_input IS DISTINCT FROM (initial.input_json || jsonb_build_object(
                    'evidence',(initial.input_json->'evidence') || additional_evidence))
                OR p_provenance IS DISTINCT FROM ((initial.provenance - 'authorization_receipt') ||
                    jsonb_build_object('witness_identities',witnesses,'supplementary_request_ids',request_ids))
                OR (SELECT count(*) FROM jsonb_object_keys(witnesses)) <>
                    jsonb_array_length(p_input->'evidence')
                OR EXISTS (SELECT 1 FROM jsonb_array_elements(p_input->'evidence') e
                    WHERE NOT (witnesses ? (e->>'id')))
                OR j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp()
                THEN RETURN; END IF;

            SELECT i.* INTO prior FROM report_analysis.input_contexts i WHERE i.job_id = p_job AND i.revision = 2;
            IF FOUND THEN
                IF prior.input_json = p_input AND
                    (prior.provenance - 'authorization_receipt' - 'seal_read_receipts') = p_provenance
                    THEN RETURN QUERY SELECT prior.context_ref,prior.input_json::text,prior.context_hash; END IF;
                RETURN;
            END IF;
            IF EXISTS (SELECT 1 FROM agent_jobs.model_calls m WHERE m.job_id = p_job
                AND m.step_key = 'report-v1/generation/1')
                OR EXISTS (SELECT 1 FROM agent_jobs.candidates c WHERE c.job_id = p_job)
                THEN RETURN; END IF;

            provenance := p_provenance || jsonb_build_object('authorization_receipt',p_authorization,
                'seal_read_receipts',p_proofs);
            INSERT INTO report_analysis.input_contexts AS i(context_ref,job_id,revision,input_json,provenance,context_hash)
            VALUES(p_job || '/input/final',p_job,2,p_input,provenance,
                encode(sha256(convert_to(jsonb_build_object('input',p_input,'provenance',provenance)::text,'UTF8')),'hex'))
            RETURNING i.context_ref,i.input_json::text,i.context_hash INTO context_ref,input_json,context_hash;
            IF j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp()
                THEN RAISE EXCEPTION 'Agent lease expired during final input sealing' USING ERRCODE = '55000'; END IF;
            RETURN NEXT;
        END
        $body$;
        REVOKE ALL ON FUNCTION report_analysis.seal_cumulative_input(text,int,uuid,text,text,uuid,jsonb,jsonb,jsonb) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.seal_cumulative_input(text,int,uuid,text,text,uuid,jsonb,jsonb,jsonb)
            TO orgpilot_api;

        CREATE OR REPLACE FUNCTION report_analysis.reserve_supplementary_request(p_job text,p_attempt int,p_token uuid,
            p_report text,p_context_hash text,p_authorization uuid,p_ordinal int,p_request text,p_maximum int)
        RETURNS TABLE(status text,request_id text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE
            j agent_jobs.jobs%ROWTYPE;
            prior report_analysis.evidence_requests%ROWTYPE;
            request_digest text;
            next_ordinal int;
            request_limit int;
            reserved_id text;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeSignal'
                OR j.trusted_context->>'resource' IS DISTINCT FROM 'report-package'
                OR j.trusted_context->>'purpose' IS DISTINCT FROM 'monitor-performance'
                OR j.trusted_context->>'contract_version' IS DISTINCT FROM '1.0'
                OR j.trusted_context->>'prompt_version' IS DISTINCT FROM 'report-v1'
                OR p_ordinal IS NULL OR p_ordinal <= 0
                OR p_maximum IS NULL OR p_maximum <= 0 OR p_request IS NULL
                OR NOT EXISTS (
                    SELECT 1 FROM report_analysis.input_contexts i
                    WHERE i.context_ref = j.input_context_ref AND i.job_id = p_job
                        AND i.context_hash = p_context_hash
                        AND i.provenance->>'report_id' = p_report
                        AND i.provenance->>'snapshot_id' = j.trusted_context->>'snapshot_id'
                        AND i.provenance->>'scope_fingerprint' = j.trusted_context->>'scope_fingerprint'
                        AND i.provenance->>'organization_version' = j.trusted_context->>'organization_version'
                        AND i.provenance->>'policy_version' = j.trusted_context->>'policy_version'
                        AND i.provenance->>'configuration_version' = j.trusted_context->>'configuration_version')
                OR NOT EXISTS (
                    SELECT 1 FROM scoped_evidence.read_receipts e
                    WHERE e.query_id = p_authorization AND e.agent_job_id = p_job
                        AND e.agent_attempt_number = p_attempt AND e.manager_id = j.trusted_context->>'actor_id'
                        AND e.snapshot_id = j.trusted_context->>'snapshot_id'
                        AND e.organization_version = j.trusted_context->>'organization_version'
                        AND e.policy_version = j.trusted_context->>'policy_version'
                        AND e.scope_id = j.trusted_context->>'scope_id'
                        AND e.resource = 'report-package' AND e.purpose = 'monitor-performance'
                        AND e.outcome = 'available')
                THEN RETURN QUERY SELECT 'rejected'::text,NULL::text; RETURN; END IF;

            request_digest := encode(sha256(convert_to(p_request,'UTF8')),'hex');
            SELECT e.* INTO prior FROM report_analysis.evidence_requests e
                WHERE e.job_id = p_job AND e.ordinal = p_ordinal;
            IF FOUND THEN
                IF prior.request_hash IS DISTINCT FROM request_digest
                    OR prior.input_context_ref IS DISTINCT FROM j.input_context_ref THEN
                    RETURN QUERY SELECT 'identity-conflict'::text,NULL::text;
                ELSE
                    RETURN QUERY SELECT 'existing'::text,prior.request_id;
                END IF;
                RETURN;
            END IF;

            IF EXISTS (SELECT 1 FROM report_analysis.input_contexts i WHERE i.job_id = p_job AND i.revision = 2)
                OR EXISTS (SELECT 1 FROM agent_jobs.model_calls m WHERE m.job_id = p_job
                    AND m.step_key = 'report-v1/generation/1')
                OR EXISTS (SELECT 1 FROM agent_jobs.candidates c WHERE c.job_id = p_job)
                THEN RETURN QUERY SELECT 'rejected'::text,NULL::text; RETURN; END IF;

            -- The first admitted request freezes the configured bound for
            -- this logical job; a new attempt/config reload cannot reset it.
            SELECT coalesce(max(e.ordinal),0)+1,coalesce(min(e.maximum_requests),p_maximum)
                INTO next_ordinal,request_limit
                FROM report_analysis.evidence_requests e WHERE e.job_id = p_job;
            IF p_ordinal > request_limit THEN
                RETURN QUERY SELECT 'limit-reached'::text,NULL::text; RETURN;
            END IF;
            IF p_ordinal <> next_ordinal THEN
                RETURN QUERY SELECT 'identity-conflict'::text,NULL::text; RETURN;
            END IF;
            reserved_id := p_job || '/evidence-request/' || p_ordinal::text;
            IF j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp() THEN
                RETURN QUERY SELECT 'rejected'::text,NULL::text; RETURN;
            END IF;
            INSERT INTO report_analysis.evidence_requests(job_id,ordinal,request_id,attempt_number,
                input_context_ref,request_hash,request_json,maximum_requests,authorization_receipt)
            VALUES(p_job,p_ordinal,reserved_id,p_attempt,j.input_context_ref,request_digest,
                CASE WHEN octet_length(p_request) <= 32768 THEN p_request ELSE NULL END,
                request_limit,p_authorization);
            RETURN QUERY SELECT 'admitted'::text,reserved_id;
        END
        $body$;

        CREATE OR REPLACE FUNCTION report_analysis.complete_supplementary_request(p_job text,p_attempt int,p_token uuid,
            p_report text,p_context_hash text,p_authorization uuid,p_ordinal int,p_request_id text,
            p_result jsonb,p_provenance jsonb,p_read uuid)
        RETURNS text LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE
            j agent_jobs.jobs%ROWTYPE;
            admitted report_analysis.evidence_requests%ROWTYPE;
            prior report_analysis.evidence_request_results%ROWTYPE;
            input_json jsonb;
            request_status text;
            result_scope text;
            retained jsonb;
            result_digest text;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeSignal'
                OR jsonb_typeof(p_result) IS DISTINCT FROM 'object'
                OR jsonb_typeof(p_provenance) IS DISTINCT FROM 'object'
                OR octet_length(p_result::text) > 131072 OR octet_length(p_provenance::text) > 131072
                OR p_result->>'schema_version' IS DISTINCT FROM '1.0'
                OR p_result->>'request_id' IS DISTINCT FROM p_request_id
                OR jsonb_typeof(p_result->'evidence') IS DISTINCT FROM 'array'
                OR jsonb_typeof(p_result->'evidence_refs') IS DISTINCT FROM 'array'
                OR jsonb_typeof(p_provenance->'witness_identities') IS DISTINCT FROM 'object'
                OR NOT EXISTS (
                    SELECT 1 FROM scoped_evidence.read_receipts e
                    WHERE e.query_id = p_authorization AND e.agent_job_id = p_job
                        AND e.agent_attempt_number = p_attempt AND e.manager_id = j.trusted_context->>'actor_id'
                        AND e.snapshot_id = j.trusted_context->>'snapshot_id'
                        AND e.organization_version = j.trusted_context->>'organization_version'
                        AND e.policy_version = j.trusted_context->>'policy_version'
                        AND e.scope_id = j.trusted_context->>'scope_id'
                        AND e.resource = 'report-package' AND e.purpose = 'monitor-performance'
                        AND e.outcome = 'available')
                THEN RETURN NULL; END IF;

            SELECT a.* INTO admitted FROM report_analysis.evidence_requests a
                WHERE a.job_id = p_job AND a.ordinal = p_ordinal AND a.request_id = p_request_id
                    AND a.input_context_ref = j.input_context_ref;
            IF NOT FOUND THEN RETURN NULL; END IF;
            SELECT i.input_json INTO input_json FROM report_analysis.input_contexts i
                WHERE i.job_id = p_job AND i.context_ref = j.input_context_ref
                    AND i.context_hash = p_context_hash AND i.provenance->>'report_id' = p_report;
            IF NOT FOUND THEN RETURN NULL; END IF;
            request_status := p_result->>'status';
            IF request_status IS NULL OR request_status NOT IN ('available','data_unavailable','refused_out_of_scope',
                    'invalid_request','limit_reached','execution_failed')
                OR jsonb_array_length(p_result->'evidence') > 20
                OR jsonb_array_length(p_result->'evidence_refs') > 20
                OR (request_status = 'available') <> (jsonb_array_length(p_result->'evidence_refs') > 0)
                OR (request_status <> 'available' AND p_result->'evidence' <> '[]'::jsonb)
                OR (SELECT count(*) FROM report_analysis.evidence_requests a
                    JOIN report_analysis.evidence_request_results r USING(request_id)
                    WHERE a.job_id = p_job AND a.ordinal < p_ordinal) <> p_ordinal - 1
                THEN RETURN NULL; END IF;

            IF request_status IN ('available','data_unavailable','limit_reached') THEN
                IF p_read IS NULL OR admitted.request_json IS NULL THEN RETURN NULL; END IF;
                result_scope := admitted.request_json::jsonb#>>'{parameters,entity_id}';
                IF NOT EXISTS (
                    SELECT 1 FROM scoped_evidence.read_receipts e
                    WHERE e.query_id = p_read AND e.agent_job_id = p_job AND e.agent_attempt_number = p_attempt
                        AND e.manager_id = j.trusted_context->>'actor_id'
                        AND e.snapshot_id = j.trusted_context->>'snapshot_id'
                        AND e.organization_version = j.trusted_context->>'organization_version'
                        AND e.policy_version = j.trusted_context->>'policy_version'
                        AND e.resource = 'metrics' AND e.purpose = 'monitor-performance'
                        AND e.scope_id = result_scope
                        AND e.outcome = CASE WHEN request_status = 'data_unavailable' THEN 'data_unavailable'
                            ELSE 'available' END
                        AND e.result_hash = p_provenance->>'read_result_hash')
                    THEN RETURN NULL; END IF;
            ELSIF p_read IS NOT NULL OR p_provenance->>'read_result_hash' IS NOT NULL THEN
                RETURN NULL;
            END IF;

            -- Resolve references only against the actual initial input, previously
            -- completed logical requests and this newly delivered payload.
            SELECT coalesce(jsonb_object_agg(item->>'id',item),'{}'::jsonb) INTO retained
            FROM (
                SELECT value AS item FROM jsonb_array_elements(input_json->'evidence')
                UNION ALL
                SELECT element.value FROM report_analysis.evidence_requests a
                JOIN report_analysis.evidence_request_results r USING(request_id)
                CROSS JOIN LATERAL jsonb_array_elements(r.result_json->'evidence') element
                WHERE a.job_id = p_job AND a.ordinal < p_ordinal
            ) previous;
            IF EXISTS (
                SELECT 1 FROM jsonb_array_elements(p_result->'evidence') e
                WHERE e->>'id' IS NULL OR retained ? (e->>'id')
                    OR NOT (p_result->'evidence_refs' ? (e->>'id'))
                    OR e->>'kind' IS DISTINCT FROM 'metric' OR e->>'entity_id' IS DISTINCT FROM result_scope)
                OR (SELECT count(DISTINCT e->>'id') FROM jsonb_array_elements(p_result->'evidence') e)
                    <> jsonb_array_length(p_result->'evidence')
                OR (SELECT count(DISTINCT value) FROM jsonb_array_elements_text(p_result->'evidence_refs'))
                    <> jsonb_array_length(p_result->'evidence_refs')
                OR EXISTS (
                    SELECT 1 FROM jsonb_array_elements_text(p_result->'evidence_refs') ref
                    WHERE NOT (p_provenance->'witness_identities' ? ref)
                        OR NOT (retained ? ref OR EXISTS (
                            SELECT 1 FROM jsonb_array_elements(p_result->'evidence') e WHERE e->>'id' = ref)))
                OR EXISTS (
                    SELECT 1 FROM jsonb_object_keys(p_provenance->'witness_identities') key
                    WHERE NOT (p_result->'evidence_refs' ? key))
                THEN RETURN NULL; END IF;

            SELECT r.* INTO prior FROM report_analysis.evidence_request_results r WHERE r.request_id = p_request_id;
            IF FOUND THEN
                IF prior.job_id = p_job AND prior.result_json = p_result AND prior.provenance = p_provenance
                    AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp()
                    THEN RETURN prior.result_json::text; END IF;
                RETURN NULL;
            END IF;
            IF EXISTS (SELECT 1 FROM report_analysis.input_contexts i WHERE i.job_id = p_job AND i.revision = 2)
                OR EXISTS (SELECT 1 FROM agent_jobs.model_calls m WHERE m.job_id = p_job
                    AND m.step_key = 'report-v1/generation/1')
                OR EXISTS (SELECT 1 FROM agent_jobs.candidates c WHERE c.job_id = p_job)
                OR j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp()
                THEN RETURN NULL; END IF;
            result_digest := encode(sha256(convert_to(jsonb_build_object(
                'result',p_result,'provenance',p_provenance)::text,'UTF8')),'hex');
            INSERT INTO report_analysis.evidence_request_results(request_id,job_id,attempt_number,
                result_json,provenance,read_receipt,result_hash)
            VALUES(p_request_id,p_job,p_attempt,p_result,p_provenance,p_read,result_digest);
            RETURN p_result::text;
        END
        $body$;

        CREATE OR REPLACE FUNCTION report_analysis.read_generation_binding(p_job text, p_attempt int,
            p_token uuid, p_candidate text, p_call uuid)
        RETURNS TABLE (job_type text, input_context_ref text, input_json text, context_hash text,
            provenance_json text, candidate_ref text, candidate_hash text, candidate_payload text,
            call_id uuid, request_hash text, model text, output_bound int, completion text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE j agent_jobs.jobs%ROWTYPE;
        BEGIN
            j := agent_jobs.current_attempt(p_job, p_attempt, p_token);
            IF j.job_id IS NULL OR j.job_type NOT IN ('AnalyzeSignal', 'WriteManagerReport')
                OR j.trusted_context->>'contract_version' IS DISTINCT FROM '1.0'
                OR j.trusted_context->>'prompt_version' IS DISTINCT FROM 'report-v1' THEN
                RETURN;
            END IF;
            -- A sealed context must not be validated against its old projection.
            IF EXISTS (SELECT 1 FROM report_analysis.input_contexts i WHERE i.job_id = p_job AND i.revision = 2)
                THEN RETURN; END IF;
            RETURN QUERY
                SELECT j.job_type, i.context_ref, i.input_json::text, i.context_hash,
                    i.provenance::text, g.candidate_ref, g.payload_hash, g.payload::text,
                    m.call_id, m.request_hash, m.model, m.output_bound, m.completion
                FROM report_analysis.input_contexts i
                JOIN agent_jobs.candidates g ON g.job_id = i.job_id
                    AND g.input_context_ref = i.context_ref
                JOIN agent_jobs.model_calls m ON m.job_id = g.job_id
                    AND m.step_key = 'report-v1/generation/1'
                WHERE i.job_id = j.job_id AND i.context_ref = j.input_context_ref
                    AND g.candidate_ref = p_candidate AND g.candidate_kind = 'generation'
                    AND g.revision = 1 AND g.predecessor_ref IS NULL
                    AND m.call_id = p_call AND m.state = 'succeeded'
                    AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp();
        END
        $function$;

        CREATE OR REPLACE FUNCTION report_analysis.read_correction_binding(p_job text,p_attempt int,p_token uuid,
            p_candidate text,p_call uuid)
        RETURNS TABLE(job_type text,input_context_ref text,input_json text,context_hash text,provenance_json text,
            candidate_ref text,candidate_hash text,candidate_payload text,call_id uuid,request_hash text,model text,
            output_bound int,completion text,correction_prompt text,revision int,correction_receipt text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE j agent_jobs.jobs%ROWTYPE;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeSignal'
                OR j.trusted_context->>'contract_version' IS DISTINCT FROM '1.0'
                OR j.trusted_context->>'prompt_version' IS DISTINCT FROM 'report-v1' THEN RETURN; END IF;
            -- A sealed context must not be validated against its old projection.
            IF EXISTS (SELECT 1 FROM report_analysis.input_contexts i WHERE i.job_id = p_job AND i.revision = 2)
                THEN RETURN; END IF;
            RETURN QUERY SELECT j.job_type,i.context_ref,i.input_json::text,i.context_hash,i.provenance::text,
                c.candidate_ref,c.payload_hash,c.payload::text,m.call_id,m.request_hash,m.model,m.output_bound,m.completion,
                r.provenance->>'correction_prompt',c.revision,r.receipt_id
            FROM report_analysis.input_contexts i
            JOIN report_analysis.validation_receipts r ON r.job_id = i.job_id AND r.input_context_ref = i.context_ref
                AND r.status = 'needs-correction' AND r.receipt_id = p_job || '/validation/correction/1'
            JOIN agent_jobs.candidates c ON c.job_id = i.job_id AND c.input_context_ref = i.context_ref
                AND c.predecessor_ref = r.candidate_ref AND c.revision = (r.provenance->>'correction_revision')::int
                AND c.candidate_kind = 'correction'
            JOIN agent_jobs.model_calls m ON m.job_id = c.job_id AND m.step_key = 'report-v1/correction/1'
                AND m.model = r.provenance->>'model'
            WHERE i.job_id = j.job_id AND i.context_ref = j.input_context_ref
                AND i.context_hash = r.provenance->>'context_hash'
                AND c.candidate_ref = p_candidate AND m.call_id = p_call AND m.state = 'succeeded'
                AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp();
        END
        $body$;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE OR REPLACE FUNCTION report_analysis.reserve_supplementary_request(p_job text,p_attempt int,p_token uuid,
            p_report text,p_context_hash text,p_authorization uuid,p_ordinal int,p_request text,p_maximum int)
        RETURNS TABLE(status text,request_id text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE
            j agent_jobs.jobs%ROWTYPE;
            prior report_analysis.evidence_requests%ROWTYPE;
            request_digest text;
            next_ordinal int;
            request_limit int;
            reserved_id text;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeSignal'
                OR j.trusted_context->>'resource' IS DISTINCT FROM 'report-package'
                OR j.trusted_context->>'purpose' IS DISTINCT FROM 'monitor-performance'
                OR j.trusted_context->>'contract_version' IS DISTINCT FROM '1.0'
                OR j.trusted_context->>'prompt_version' IS DISTINCT FROM 'report-v1'
                OR p_ordinal IS NULL OR p_ordinal <= 0
                OR p_maximum IS NULL OR p_maximum <= 0 OR p_request IS NULL
                OR NOT EXISTS (
                    SELECT 1 FROM report_analysis.input_contexts i
                    WHERE i.context_ref = j.input_context_ref AND i.job_id = p_job
                        AND i.context_hash = p_context_hash
                        AND i.provenance->>'report_id' = p_report
                        AND i.provenance->>'snapshot_id' = j.trusted_context->>'snapshot_id'
                        AND i.provenance->>'scope_fingerprint' = j.trusted_context->>'scope_fingerprint'
                        AND i.provenance->>'organization_version' = j.trusted_context->>'organization_version'
                        AND i.provenance->>'policy_version' = j.trusted_context->>'policy_version'
                        AND i.provenance->>'configuration_version' = j.trusted_context->>'configuration_version')
                OR NOT EXISTS (
                    SELECT 1 FROM scoped_evidence.read_receipts e
                    WHERE e.query_id = p_authorization AND e.agent_job_id = p_job
                        AND e.agent_attempt_number = p_attempt AND e.manager_id = j.trusted_context->>'actor_id'
                        AND e.snapshot_id = j.trusted_context->>'snapshot_id'
                        AND e.organization_version = j.trusted_context->>'organization_version'
                        AND e.policy_version = j.trusted_context->>'policy_version'
                        AND e.scope_id = j.trusted_context->>'scope_id'
                        AND e.resource = 'report-package' AND e.purpose = 'monitor-performance'
                        AND e.outcome = 'available')
                THEN RETURN QUERY SELECT 'rejected'::text,NULL::text; RETURN; END IF;

            request_digest := encode(sha256(convert_to(p_request,'UTF8')),'hex');
            SELECT e.* INTO prior FROM report_analysis.evidence_requests e
                WHERE e.job_id = p_job AND e.ordinal = p_ordinal;
            IF FOUND THEN
                IF prior.request_hash IS DISTINCT FROM request_digest
                    OR prior.input_context_ref IS DISTINCT FROM j.input_context_ref THEN
                    RETURN QUERY SELECT 'identity-conflict'::text,NULL::text;
                ELSE
                    RETURN QUERY SELECT 'existing'::text,prior.request_id;
                END IF;
                RETURN;
            END IF;

            -- The first admitted request freezes the configured bound for
            -- this logical job; a new attempt/config reload cannot reset it.
            SELECT coalesce(max(e.ordinal),0)+1,coalesce(min(e.maximum_requests),p_maximum)
                INTO next_ordinal,request_limit
                FROM report_analysis.evidence_requests e WHERE e.job_id = p_job;
            IF p_ordinal > request_limit THEN
                RETURN QUERY SELECT 'limit-reached'::text,NULL::text; RETURN;
            END IF;
            IF p_ordinal <> next_ordinal THEN
                RETURN QUERY SELECT 'identity-conflict'::text,NULL::text; RETURN;
            END IF;
            reserved_id := p_job || '/evidence-request/' || p_ordinal::text;
            IF j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp() THEN
                RETURN QUERY SELECT 'rejected'::text,NULL::text; RETURN;
            END IF;
            INSERT INTO report_analysis.evidence_requests(job_id,ordinal,request_id,attempt_number,
                input_context_ref,request_hash,request_json,maximum_requests,authorization_receipt)
            VALUES(p_job,p_ordinal,reserved_id,p_attempt,j.input_context_ref,request_digest,
                CASE WHEN octet_length(p_request) <= 32768 THEN p_request ELSE NULL END,
                request_limit,p_authorization);
            RETURN QUERY SELECT 'admitted'::text,reserved_id;
        END
        $body$;

        CREATE OR REPLACE FUNCTION report_analysis.complete_supplementary_request(p_job text,p_attempt int,p_token uuid,
            p_report text,p_context_hash text,p_authorization uuid,p_ordinal int,p_request_id text,
            p_result jsonb,p_provenance jsonb,p_read uuid)
        RETURNS text LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE
            j agent_jobs.jobs%ROWTYPE;
            admitted report_analysis.evidence_requests%ROWTYPE;
            prior report_analysis.evidence_request_results%ROWTYPE;
            input_json jsonb;
            request_status text;
            result_scope text;
            retained jsonb;
            result_digest text;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeSignal'
                OR jsonb_typeof(p_result) IS DISTINCT FROM 'object'
                OR jsonb_typeof(p_provenance) IS DISTINCT FROM 'object'
                OR octet_length(p_result::text) > 131072 OR octet_length(p_provenance::text) > 131072
                OR p_result->>'schema_version' IS DISTINCT FROM '1.0'
                OR p_result->>'request_id' IS DISTINCT FROM p_request_id
                OR jsonb_typeof(p_result->'evidence') IS DISTINCT FROM 'array'
                OR jsonb_typeof(p_result->'evidence_refs') IS DISTINCT FROM 'array'
                OR jsonb_typeof(p_provenance->'witness_identities') IS DISTINCT FROM 'object'
                OR NOT EXISTS (
                    SELECT 1 FROM scoped_evidence.read_receipts e
                    WHERE e.query_id = p_authorization AND e.agent_job_id = p_job
                        AND e.agent_attempt_number = p_attempt AND e.manager_id = j.trusted_context->>'actor_id'
                        AND e.snapshot_id = j.trusted_context->>'snapshot_id'
                        AND e.organization_version = j.trusted_context->>'organization_version'
                        AND e.policy_version = j.trusted_context->>'policy_version'
                        AND e.scope_id = j.trusted_context->>'scope_id'
                        AND e.resource = 'report-package' AND e.purpose = 'monitor-performance'
                        AND e.outcome = 'available')
                THEN RETURN NULL; END IF;

            SELECT a.* INTO admitted FROM report_analysis.evidence_requests a
                WHERE a.job_id = p_job AND a.ordinal = p_ordinal AND a.request_id = p_request_id
                    AND a.input_context_ref = j.input_context_ref;
            IF NOT FOUND THEN RETURN NULL; END IF;
            SELECT i.input_json INTO input_json FROM report_analysis.input_contexts i
                WHERE i.job_id = p_job AND i.context_ref = j.input_context_ref
                    AND i.context_hash = p_context_hash AND i.provenance->>'report_id' = p_report;
            IF NOT FOUND THEN RETURN NULL; END IF;
            request_status := p_result->>'status';
            IF request_status IS NULL OR request_status NOT IN ('available','data_unavailable','refused_out_of_scope',
                    'invalid_request','limit_reached','execution_failed')
                OR jsonb_array_length(p_result->'evidence') > 20
                OR jsonb_array_length(p_result->'evidence_refs') > 20
                OR (request_status = 'available') <> (jsonb_array_length(p_result->'evidence_refs') > 0)
                OR (request_status <> 'available' AND p_result->'evidence' <> '[]'::jsonb)
                OR (SELECT count(*) FROM report_analysis.evidence_requests a
                    JOIN report_analysis.evidence_request_results r USING(request_id)
                    WHERE a.job_id = p_job AND a.ordinal < p_ordinal) <> p_ordinal - 1
                THEN RETURN NULL; END IF;

            IF request_status IN ('available','data_unavailable','limit_reached') THEN
                IF p_read IS NULL OR admitted.request_json IS NULL THEN RETURN NULL; END IF;
                result_scope := admitted.request_json::jsonb#>>'{parameters,entity_id}';
                IF NOT EXISTS (
                    SELECT 1 FROM scoped_evidence.read_receipts e
                    WHERE e.query_id = p_read AND e.agent_job_id = p_job AND e.agent_attempt_number = p_attempt
                        AND e.manager_id = j.trusted_context->>'actor_id'
                        AND e.snapshot_id = j.trusted_context->>'snapshot_id'
                        AND e.organization_version = j.trusted_context->>'organization_version'
                        AND e.policy_version = j.trusted_context->>'policy_version'
                        AND e.resource = 'metrics' AND e.purpose = 'monitor-performance'
                        AND e.scope_id = result_scope
                        AND e.outcome = CASE WHEN request_status = 'data_unavailable' THEN 'data_unavailable'
                            ELSE 'available' END
                        AND e.result_hash = p_provenance->>'read_result_hash')
                    THEN RETURN NULL; END IF;
            ELSIF p_read IS NOT NULL OR p_provenance->>'read_result_hash' IS NOT NULL THEN
                RETURN NULL;
            END IF;

            -- Resolve references only against the actual initial input, previously
            -- completed logical requests and this newly delivered payload.
            SELECT coalesce(jsonb_object_agg(item->>'id',item),'{}'::jsonb) INTO retained
            FROM (
                SELECT value AS item FROM jsonb_array_elements(input_json->'evidence')
                UNION ALL
                SELECT element.value FROM report_analysis.evidence_requests a
                JOIN report_analysis.evidence_request_results r USING(request_id)
                CROSS JOIN LATERAL jsonb_array_elements(r.result_json->'evidence') element
                WHERE a.job_id = p_job AND a.ordinal < p_ordinal
            ) previous;
            IF EXISTS (
                SELECT 1 FROM jsonb_array_elements(p_result->'evidence') e
                WHERE e->>'id' IS NULL OR retained ? (e->>'id')
                    OR NOT (p_result->'evidence_refs' ? (e->>'id'))
                    OR e->>'kind' IS DISTINCT FROM 'metric' OR e->>'entity_id' IS DISTINCT FROM result_scope)
                OR (SELECT count(DISTINCT e->>'id') FROM jsonb_array_elements(p_result->'evidence') e)
                    <> jsonb_array_length(p_result->'evidence')
                OR (SELECT count(DISTINCT value) FROM jsonb_array_elements_text(p_result->'evidence_refs'))
                    <> jsonb_array_length(p_result->'evidence_refs')
                OR EXISTS (
                    SELECT 1 FROM jsonb_array_elements_text(p_result->'evidence_refs') ref
                    WHERE NOT (p_provenance->'witness_identities' ? ref)
                        OR NOT (retained ? ref OR EXISTS (
                            SELECT 1 FROM jsonb_array_elements(p_result->'evidence') e WHERE e->>'id' = ref)))
                OR EXISTS (
                    SELECT 1 FROM jsonb_object_keys(p_provenance->'witness_identities') key
                    WHERE NOT (p_result->'evidence_refs' ? key))
                THEN RETURN NULL; END IF;

            SELECT r.* INTO prior FROM report_analysis.evidence_request_results r WHERE r.request_id = p_request_id;
            IF FOUND THEN
                IF prior.job_id = p_job AND prior.result_json = p_result AND prior.provenance = p_provenance
                    AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp()
                    THEN RETURN prior.result_json::text; END IF;
                RETURN NULL;
            END IF;
            IF EXISTS (SELECT 1 FROM agent_jobs.candidates c WHERE c.job_id = p_job)
                OR j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp()
                THEN RETURN NULL; END IF;
            result_digest := encode(sha256(convert_to(jsonb_build_object(
                'result',p_result,'provenance',p_provenance)::text,'UTF8')),'hex');
            INSERT INTO report_analysis.evidence_request_results(request_id,job_id,attempt_number,
                result_json,provenance,read_receipt,result_hash)
            VALUES(p_request_id,p_job,p_attempt,p_result,p_provenance,p_read,result_digest);
            RETURN p_result::text;
        END
        $body$;

        CREATE OR REPLACE FUNCTION report_analysis.read_generation_binding(p_job text, p_attempt int,
            p_token uuid, p_candidate text, p_call uuid)
        RETURNS TABLE (job_type text, input_context_ref text, input_json text, context_hash text,
            provenance_json text, candidate_ref text, candidate_hash text, candidate_payload text,
            call_id uuid, request_hash text, model text, output_bound int, completion text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE j agent_jobs.jobs%ROWTYPE;
        BEGIN
            j := agent_jobs.current_attempt(p_job, p_attempt, p_token);
            IF j.job_id IS NULL OR j.job_type NOT IN ('AnalyzeSignal', 'WriteManagerReport')
                OR j.trusted_context->>'contract_version' IS DISTINCT FROM '1.0'
                OR j.trusted_context->>'prompt_version' IS DISTINCT FROM 'report-v1' THEN
                RETURN;
            END IF;
            RETURN QUERY
                SELECT j.job_type, i.context_ref, i.input_json::text, i.context_hash,
                    i.provenance::text, g.candidate_ref, g.payload_hash, g.payload::text,
                    m.call_id, m.request_hash, m.model, m.output_bound, m.completion
                FROM report_analysis.input_contexts i
                JOIN agent_jobs.candidates g ON g.job_id = i.job_id
                    AND g.input_context_ref = i.context_ref
                JOIN agent_jobs.model_calls m ON m.job_id = g.job_id
                    AND m.step_key = 'report-v1/generation/1'
                WHERE i.job_id = j.job_id AND i.context_ref = j.input_context_ref
                    AND g.candidate_ref = p_candidate AND g.candidate_kind = 'generation'
                    AND g.revision = 1 AND g.predecessor_ref IS NULL
                    AND m.call_id = p_call AND m.state = 'succeeded'
                    AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp();
        END
        $function$;

        CREATE OR REPLACE FUNCTION report_analysis.read_correction_binding(p_job text,p_attempt int,p_token uuid,
            p_candidate text,p_call uuid)
        RETURNS TABLE(job_type text,input_context_ref text,input_json text,context_hash text,provenance_json text,
            candidate_ref text,candidate_hash text,candidate_payload text,call_id uuid,request_hash text,model text,
            output_bound int,completion text,correction_prompt text,revision int,correction_receipt text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE j agent_jobs.jobs%ROWTYPE;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeSignal'
                OR j.trusted_context->>'contract_version' IS DISTINCT FROM '1.0'
                OR j.trusted_context->>'prompt_version' IS DISTINCT FROM 'report-v1' THEN RETURN; END IF;
            RETURN QUERY SELECT j.job_type,i.context_ref,i.input_json::text,i.context_hash,i.provenance::text,
                c.candidate_ref,c.payload_hash,c.payload::text,m.call_id,m.request_hash,m.model,m.output_bound,m.completion,
                r.provenance->>'correction_prompt',c.revision,r.receipt_id
            FROM report_analysis.input_contexts i
            JOIN report_analysis.validation_receipts r ON r.job_id = i.job_id AND r.input_context_ref = i.context_ref
                AND r.status = 'needs-correction' AND r.receipt_id = p_job || '/validation/correction/1'
            JOIN agent_jobs.candidates c ON c.job_id = i.job_id AND c.input_context_ref = i.context_ref
                AND c.predecessor_ref = r.candidate_ref AND c.revision = (r.provenance->>'correction_revision')::int
                AND c.candidate_kind = 'correction'
            JOIN agent_jobs.model_calls m ON m.job_id = c.job_id AND m.step_key = 'report-v1/correction/1'
                AND m.model = r.provenance->>'model'
            WHERE i.job_id = j.job_id AND i.context_ref = j.input_context_ref
                AND i.context_hash = r.provenance->>'context_hash'
                AND c.candidate_ref = p_candidate AND m.call_id = p_call AND m.state = 'succeeded'
                AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp();
        END
        $body$;
        DELETE FROM report_analysis.input_contexts WHERE revision = 2;
        DROP FUNCTION report_analysis.seal_cumulative_input(text,int,uuid,text,text,uuid,jsonb,jsonb,jsonb);
        """);
}
