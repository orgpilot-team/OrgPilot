using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Migrations;

[DbContext(typeof(AgentJobDbContext))]
[Migration("20261208110000_DocumentRequestBinding")]
public sealed class DocumentRequestBinding : Migration
{
    // Only provider-specific functions and grants change. No table DDL.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION agent_jobs.enqueue_document(p_job text,p_type text,p_run text,p_key text,
            p_input text,p_context jsonb,p_deadline timestamptz,p_trace text,p_dependencies jsonb)
        RETURNS text LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE
            receipt agent_jobs.document_receipts%ROWTYPE;
            prior agent_jobs.jobs%ROWTYPE;
        BEGIN
            IF p_type IS DISTINCT FROM 'AnalyzeDocument'
                OR p_context->>'resource' IS DISTINCT FROM 'document'
                OR p_context->>'purpose' IS DISTINCT FROM 'decision-proposal'
                OR p_context->>'prompt_version' IS DISTINCT FROM 'document-selection-v1'
                OR p_context->>'contract_version' IS DISTINCT FROM '1.0' THEN
                RAISE EXCEPTION 'Invalid document job context' USING ERRCODE = '22023';
            END IF;
            SELECT d.* INTO receipt FROM agent_jobs.document_receipts d
                WHERE d.receipt_ref = p_context->>'subject_ref'
                    AND d.actor_id = p_context->>'actor_id' AND d.run_key = coalesce(p_run,'')
                    AND d.payload->>'ScopeId' = p_context->>'scope_id'
                    AND d.payload#>>'{Snapshot,Id}' = p_context->>'snapshot_id'
                    AND d.payload#>>'{Snapshot,OrganizationVersion}' = p_context->>'organization_version'
                    AND d.payload#>>'{Snapshot,PolicyVersion}' = p_context->>'policy_version'
                    AND d.payload->>'ConfigurationVersion' = p_context->>'configuration_version'
                    AND d.payload#>>'{Parse,Status}' = 'parsed' FOR UPDATE;
            IF NOT FOUND THEN
                RAISE EXCEPTION 'Missing authorized document receipt' USING ERRCODE = '22023';
            END IF;
            SELECT j.* INTO prior FROM agent_jobs.jobs j
                WHERE j.job_type = p_type AND j.trusted_context->>'subject_ref' = receipt.receipt_ref;
            IF FOUND THEN
                IF prior.job_id IS DISTINCT FROM p_job OR prior.trusted_context IS DISTINCT FROM p_context THEN
                    RAISE EXCEPTION 'Document identity conflict' USING ERRCODE = '22023';
                END IF;
                RETURN agent_jobs.enqueue(p_job,p_type,p_run,p_key,p_input,p_context,
                    prior.deadline_at,p_trace,p_dependencies);
            END IF;
            RETURN agent_jobs.enqueue(p_job,p_type,p_run,p_key,p_input,p_context,p_deadline,p_trace,p_dependencies);
        END
        $body$;

        CREATE FUNCTION agent_jobs.read_document_binding(p_job text,p_attempt int,p_token uuid,p_candidate text)
        RETURNS TABLE(payload_json text,model_completion text,request_hash text,model text,output_bound int)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE j agent_jobs.jobs%ROWTYPE;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeDocument' THEN RETURN; END IF;
            RETURN QUERY SELECT c.payload::text,m.completion,m.request_hash,m.model,m.output_bound
                FROM agent_jobs.candidates c JOIN agent_jobs.model_calls m
                    ON m.call_id::text = c.payload->>'model_call_id'
                    AND m.job_id = c.job_id AND m.step_key = 'document-selection-v1'
                    AND m.state = 'succeeded' AND m.attempt_number <= c.attempt_number
                WHERE c.job_id = j.job_id AND c.candidate_ref = p_candidate AND c.revision = 1
                    AND c.candidate_kind = 'generation' AND c.predecessor_ref IS NULL
                    AND c.input_context_ref = j.input_context_ref AND c.attempt_number <= p_attempt
                    AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp();
        END
        $body$;
        REVOKE ALL ON FUNCTION agent_jobs.enqueue_document(text,text,text,text,text,jsonb,timestamptz,text,jsonb),
            agent_jobs.read_document_binding(text,int,uuid,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION agent_jobs.enqueue_document(text,text,text,text,text,jsonb,timestamptz,text,jsonb),
            agent_jobs.read_document_binding(text,int,uuid,text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION agent_jobs.read_document_binding(text,int,uuid,text);
        DROP FUNCTION agent_jobs.enqueue_document(text,text,text,text,text,jsonb,timestamptz,text,jsonb);
        """);

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => AgentJobSchemaModel.BuildBaseline(modelBuilder);
}
