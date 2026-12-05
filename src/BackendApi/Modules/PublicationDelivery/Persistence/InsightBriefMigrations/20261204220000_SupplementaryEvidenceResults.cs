using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261204220000_SupplementaryEvidenceResults")]
public sealed class SupplementaryEvidenceResults : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE report_analysis.evidence_request_results (
            request_id text PRIMARY KEY REFERENCES report_analysis.evidence_requests(request_id),
            job_id text NOT NULL,
            attempt_number int NOT NULL,
            result_json jsonb NOT NULL CHECK (jsonb_typeof(result_json) = 'object'),
            provenance jsonb NOT NULL CHECK (jsonb_typeof(provenance) = 'object'),
            read_receipt uuid REFERENCES scoped_evidence.read_receipts(query_id),
            result_hash text NOT NULL CHECK (result_hash ~ '^[0-9a-f]{64}$'),
            created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            FOREIGN KEY (job_id,attempt_number) REFERENCES agent_jobs.attempts(job_id,attempt_number)
        );
        REVOKE ALL ON report_analysis.evidence_request_results FROM PUBLIC;

        CREATE FUNCTION report_analysis.complete_supplementary_request(p_job text,p_attempt int,p_token uuid,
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
        REVOKE ALL ON FUNCTION report_analysis.complete_supplementary_request(
            text,int,uuid,text,text,uuid,int,text,jsonb,jsonb,uuid) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.complete_supplementary_request(
            text,int,uuid,text,text,uuid,int,text,jsonb,jsonb,uuid) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_analysis.complete_supplementary_request(
            text,int,uuid,text,text,uuid,int,text,jsonb,jsonb,uuid);
        DROP TABLE report_analysis.evidence_request_results;
        """);
}
