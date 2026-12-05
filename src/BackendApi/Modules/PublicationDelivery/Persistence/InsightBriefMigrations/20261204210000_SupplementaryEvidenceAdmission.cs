using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261204210000_SupplementaryEvidenceAdmission")]
public sealed class SupplementaryEvidenceAdmission : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- Reserve a logical evidence request before parsing or running a query.
        -- Invalid/denied requests count. A recovery of the same logical step
        -- is not a new request. Results are not exposed by this admission journal.
        CREATE TABLE report_analysis.evidence_requests (
            job_id text NOT NULL,
            ordinal int NOT NULL CHECK (ordinal > 0),
            request_id text NOT NULL UNIQUE CHECK (btrim(request_id) <> ''),
            attempt_number int NOT NULL,
            input_context_ref text NOT NULL,
            request_hash text NOT NULL CHECK (request_hash ~ '^[0-9a-f]{64}$'),
            request_json text,
            maximum_requests int NOT NULL CHECK (maximum_requests > 0),
            authorization_receipt uuid NOT NULL REFERENCES scoped_evidence.read_receipts(query_id),
            created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            PRIMARY KEY (job_id, ordinal),
            FOREIGN KEY (job_id, attempt_number) REFERENCES agent_jobs.attempts(job_id, attempt_number),
            FOREIGN KEY (job_id, input_context_ref) REFERENCES report_analysis.input_contexts(job_id, context_ref),
            CHECK (ordinal <= maximum_requests),
            CHECK (request_json IS NULL OR octet_length(request_json) <= 32768),
            CHECK (request_json IS NULL OR
                request_hash = encode(sha256(convert_to(request_json, 'UTF8')), 'hex'))
        );
        REVOKE ALL ON report_analysis.evidence_requests FROM PUBLIC;

        CREATE FUNCTION report_analysis.reserve_supplementary_request(p_job text,p_attempt int,p_token uuid,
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
        REVOKE ALL ON FUNCTION report_analysis.reserve_supplementary_request(text,int,uuid,text,text,uuid,int,text,int)
            FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.reserve_supplementary_request(text,int,uuid,text,text,uuid,int,text,int)
            TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_analysis.reserve_supplementary_request(text,int,uuid,text,text,uuid,int,text,int);
        DROP TABLE report_analysis.evidence_requests;
        """);
}
