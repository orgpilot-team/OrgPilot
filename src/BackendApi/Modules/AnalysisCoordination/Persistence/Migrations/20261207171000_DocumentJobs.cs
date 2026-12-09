using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Migrations;

[DbContext(typeof(AgentJobDbContext))]
[Migration("20261207171000_DocumentJobs")]
public sealed class DocumentJobs : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE agent_jobs.document_receipts (
            receipt_ref text PRIMARY KEY,
            actor_id text NOT NULL,
            request_key text NOT NULL,
            run_key text NOT NULL,
            payload jsonb NOT NULL CHECK (jsonb_typeof(payload) = 'object'),
            created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            UNIQUE(actor_id,request_key,run_key)
        );
        CREATE TABLE agent_jobs.document_results (
            job_id text PRIMARY KEY REFERENCES agent_jobs.jobs(job_id),
            document_ref text NOT NULL REFERENCES agent_jobs.document_receipts(receipt_ref),
            attempt_number int NOT NULL,
            candidate_ref text NOT NULL,
            receipt_ref text NOT NULL UNIQUE,
            payload jsonb NOT NULL CHECK (jsonb_typeof(payload) = 'object'),
            accepted_at timestamptz NOT NULL,
            FOREIGN KEY (job_id,attempt_number) REFERENCES agent_jobs.attempts(job_id,attempt_number),
            FOREIGN KEY (job_id,candidate_ref) REFERENCES agent_jobs.candidates(job_id,candidate_ref)
        );
        REVOKE ALL ON agent_jobs.document_receipts,agent_jobs.document_results
            FROM PUBLIC,orgpilot_api,orgpilot_agent_runtime;

        CREATE FUNCTION agent_jobs.record_document(p_ref text,p_actor text,p_request text,p_run text,p_payload jsonb)
        RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        BEGIN
            IF p_payload->>'ReceiptRef' IS DISTINCT FROM p_ref
                OR p_payload->>'ActorId' IS DISTINCT FROM p_actor
                OR p_payload->>'RequestKey' IS DISTINCT FROM p_request
                OR coalesce(p_payload->>'RunId','') IS DISTINCT FROM p_run
                OR jsonb_typeof(p_payload->'Parse'->'Fragments') IS DISTINCT FROM 'array'
                OR ((p_payload->'Parse'->>'Status' = 'parsed') IS DISTINCT FROM
                    (jsonb_array_length(p_payload->'Parse'->'Fragments') > 0)) THEN
                RAISE EXCEPTION 'Invalid document receipt' USING ERRCODE = '22023';
            END IF;
            INSERT INTO agent_jobs.document_receipts(receipt_ref,actor_id,request_key,run_key,payload)
            VALUES(p_ref,p_actor,p_request,p_run,p_payload) ON CONFLICT DO NOTHING;
            RETURN EXISTS (SELECT 1 FROM agent_jobs.document_receipts d WHERE d.receipt_ref = p_ref
                AND d.actor_id = p_actor AND d.request_key = p_request AND d.run_key = p_run
                AND d.payload = p_payload);
        END
        $body$;

        CREATE FUNCTION agent_jobs.read_document_input(p_job text,p_attempt int,p_token uuid)
        RETURNS text LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE j agent_jobs.jobs%ROWTYPE;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeDocument' THEN RETURN NULL; END IF;
            RETURN (SELECT d.payload::text FROM agent_jobs.document_receipts d
                WHERE d.receipt_ref = j.trusted_context->>'subject_ref'
                    AND d.actor_id = j.trusted_context->>'actor_id' AND d.run_key = coalesce(j.run_id,'')
                    AND d.payload->>'ScopeId' = j.trusted_context->>'scope_id'
                    AND d.payload#>>'{Snapshot,Id}' = j.trusted_context->>'snapshot_id'
                    AND d.payload#>>'{Snapshot,OrganizationVersion}' = j.trusted_context->>'organization_version'
                    AND d.payload#>>'{Snapshot,PolicyVersion}' = j.trusted_context->>'policy_version'
                    AND d.payload->>'ConfigurationVersion' = j.trusted_context->>'configuration_version'
                    AND d.payload#>>'{Parse,Status}' = 'parsed');
        END
        $body$;

        CREATE FUNCTION agent_jobs.read_document_candidate(p_job text,p_attempt int,p_token uuid,p_candidate text)
        RETURNS TABLE(payload_json text,model_completion text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE j agent_jobs.jobs%ROWTYPE;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeDocument' THEN RETURN; END IF;
            RETURN QUERY SELECT c.payload::text,m.completion FROM agent_jobs.candidates c
                JOIN agent_jobs.model_calls m ON m.call_id::text = c.payload->>'model_call_id'
                    AND m.job_id = c.job_id AND m.step_key = 'document-selection-v1' AND m.state = 'succeeded'
                WHERE c.job_id = p_job AND c.candidate_ref = p_candidate AND c.revision = 1
                    AND c.candidate_kind = 'generation' AND c.input_context_ref = j.input_context_ref;
        END
        $body$;

        CREATE FUNCTION agent_jobs.accept_document(p_job text,p_attempt int,p_token uuid,p_candidate text,p_result jsonb)
        RETURNS TABLE(result_ref text,receipt_ref text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE j agent_jobs.jobs%ROWTYPE;
            d agent_jobs.document_receipts%ROWTYPE;
            accepted_ref text;
            validation_ref text;
            now_at timestamptz;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL THEN
                RETURN QUERY SELECT jobs.result_ref,r.receipt_ref FROM agent_jobs.document_results r
                    JOIN agent_jobs.jobs jobs ON jobs.job_id = r.job_id
                    JOIN agent_jobs.attempts a ON a.job_id = r.job_id AND a.attempt_number = r.attempt_number
                    WHERE r.job_id = p_job AND r.attempt_number = p_attempt AND r.candidate_ref = p_candidate
                        AND a.lease_token = p_token AND jobs.state = 'succeeded'
                        AND jobs.validation_receipt_ref = r.receipt_ref
                        AND (p_result IS NULL OR r.payload = p_result);
                RETURN;
            END IF;
            IF j.job_type <> 'AnalyzeDocument' OR p_result IS NULL OR NOT EXISTS (
                SELECT 1 FROM agent_jobs.read_document_candidate(p_job,p_attempt,p_token,p_candidate)) THEN RETURN; END IF;
            SELECT x.* INTO d FROM agent_jobs.document_receipts x
                WHERE x.receipt_ref = j.trusted_context->>'subject_ref' AND x.actor_id = j.trusted_context->>'actor_id'
                    AND x.run_key = coalesce(j.run_id,'') AND x.payload#>>'{Parse,Status}' = 'parsed';
            IF NOT FOUND OR p_result->>'DocumentRef' IS DISTINCT FROM d.receipt_ref
                OR coalesce(p_result->>'Kind','') NOT IN ('proposal','no-proposal')
                OR ((p_result->>'Kind' = 'proposal') IS DISTINCT FROM
                    (jsonb_typeof(p_result->'Draft') = 'object')) THEN
                RAISE EXCEPTION 'Invalid document acceptance' USING ERRCODE = '22023';
            END IF;
            accepted_ref := p_job || '/document-result';
            validation_ref := p_job || '/validation';
            now_at := clock_timestamp();
            IF now_at >= j.deadline_at OR now_at >= j.lease_until THEN
                RAISE EXCEPTION 'Document lease expired' USING ERRCODE = '55000';
            END IF;
            INSERT INTO agent_jobs.document_results(job_id,document_ref,attempt_number,candidate_ref,receipt_ref,
                payload,accepted_at)
            VALUES(p_job,d.receipt_ref,p_attempt,p_candidate,validation_ref,p_result,now_at);
            UPDATE agent_jobs.attempts a SET ended_at = now_at,outcome = 'succeeded'
                WHERE a.job_id = p_job AND a.attempt_number = p_attempt AND a.lease_token = p_token AND a.ended_at IS NULL;
            IF NOT FOUND THEN RAISE EXCEPTION 'Document attempt is not open' USING ERRCODE = '55000'; END IF;
            UPDATE agent_jobs.jobs x SET state = 'succeeded',result_ref = accepted_ref,
                validation_receipt_ref = validation_ref,lease_until = NULL,lease_token = NULL,finished_at = now_at
                WHERE x.job_id = p_job;
            RETURN QUERY SELECT accepted_ref,validation_ref;
        END
        $body$;

        CREATE FUNCTION agent_jobs.read_document_status(p_job text,p_actor text,p_org text,p_policy text,p_run text)
        RETURNS TABLE(state text,receipt_json text,result_json text,validation_receipt_ref text,failure_code text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
            SELECT j.state,d.payload::text,r.payload::text,j.validation_receipt_ref,j.failure_code
            FROM agent_jobs.jobs j JOIN agent_jobs.document_receipts d ON d.receipt_ref = j.trusted_context->>'subject_ref'
            LEFT JOIN agent_jobs.document_results r ON r.job_id = j.job_id AND r.receipt_ref = j.validation_receipt_ref
            WHERE j.job_id = p_job AND j.job_type = 'AnalyzeDocument' AND d.actor_id = p_actor
                AND j.trusted_context->>'actor_id' = p_actor
                AND j.trusted_context->>'organization_version' = p_org
                AND j.trusted_context->>'policy_version' = p_policy
                AND j.run_id IS NOT DISTINCT FROM p_run
        $body$;
        REVOKE ALL ON FUNCTION agent_jobs.record_document(text,text,text,text,jsonb),
            agent_jobs.read_document_input(text,int,uuid),agent_jobs.read_document_candidate(text,int,uuid,text),
            agent_jobs.accept_document(text,int,uuid,text,jsonb),
            agent_jobs.read_document_status(text,text,text,text,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION agent_jobs.record_document(text,text,text,text,jsonb),
            agent_jobs.read_document_input(text,int,uuid),agent_jobs.read_document_candidate(text,int,uuid,text),
            agent_jobs.accept_document(text,int,uuid,text,jsonb),
            agent_jobs.read_document_status(text,text,text,text,text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION agent_jobs.read_document_status(text,text,text,text,text);
        DROP FUNCTION agent_jobs.accept_document(text,int,uuid,text,jsonb);
        DROP FUNCTION agent_jobs.read_document_candidate(text,int,uuid,text);
        DROP FUNCTION agent_jobs.read_document_input(text,int,uuid);
        DROP FUNCTION agent_jobs.record_document(text,text,text,text,jsonb);
        DROP TABLE agent_jobs.document_results,agent_jobs.document_receipts;
        """);
}
