using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Migrations;

[DbContext(typeof(AgentJobDbContext))]
[Migration("20261210172000_HistoricalProductQuestionAuthority")]
public sealed class HistoricalProductQuestionAuthority : Migration
{
    // Current organization authority is distinct from historical evidence provenance.
    // The existing actor/policy predicates and replay behavior remain unchanged.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE OR REPLACE FUNCTION agent_jobs.read_question_status(p_job text,p_actor text,p_org text,p_policy text)
        RETURNS TABLE (trusted_context jsonb,state text,result_ref text,receipt_ref text,failure_code text,
        payload_json text,trace_id text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        SELECT j.trusted_context,j.state,j.result_ref,j.validation_receipt_ref,j.failure_code,
        CASE WHEN j.state = 'succeeded' THEN q.payload::text END,j.trace_id
        FROM agent_jobs.jobs j LEFT JOIN agent_jobs.question_answers q ON q.job_id = j.job_id
        AND q.receipt_ref = j.validation_receipt_ref
        WHERE j.job_id = p_job AND j.job_type = 'AnswerManagerQuestion'
        AND j.trusted_context->>'actor_id' = p_actor
        AND (CASE WHEN j.run_id IS NULL AND j.trusted_context->>'question_run_id' IS NULL THEN coalesce(j.trusted_context->>'question_authority_organization_version',j.trusted_context->>'organization_version') ELSE j.trusted_context->>'organization_version' END)=p_org
        AND j.trusted_context->>'policy_version' = p_policy
        $function$;

        CREATE OR REPLACE FUNCTION agent_jobs.read_product_question_history(p_actor text,p_org text,p_policy text,
        p_before_at timestamptz,p_before_job text,p_limit int)
        RETURNS TABLE(job_id text,created_at timestamptz,trusted_context jsonb)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog AS $history$
        SELECT j.job_id,j.created_at,j.trusted_context
        FROM agent_jobs.jobs j
        WHERE j.job_type='AnswerManagerQuestion' AND j.run_id IS NULL
        AND j.trusted_context->>'question_run_id' IS NULL
        AND j.trusted_context->>'actor_id'=p_actor
        AND coalesce(j.trusted_context->>'question_authority_organization_version',j.trusted_context->>'organization_version')=p_org
        AND j.trusted_context->>'policy_version'=p_policy
        AND ((p_before_at IS NULL AND p_before_job IS NULL)
        OR j.created_at<p_before_at OR (j.created_at=p_before_at
        AND j.job_id COLLATE "C"<p_before_job COLLATE "C"))
        AND p_limit BETWEEN 1 AND 51
        ORDER BY j.created_at DESC,j.job_id COLLATE "C" DESC
        LIMIT greatest(0,least(coalesce(p_limit,0),51))
        $history$;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE OR REPLACE FUNCTION agent_jobs.read_question_status(p_job text,p_actor text,p_org text,p_policy text)
        RETURNS TABLE (trusted_context jsonb,state text,result_ref text,receipt_ref text,failure_code text,
        payload_json text,trace_id text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        SELECT j.trusted_context,j.state,j.result_ref,j.validation_receipt_ref,j.failure_code,
        CASE WHEN j.state = 'succeeded' THEN q.payload::text END,j.trace_id
        FROM agent_jobs.jobs j LEFT JOIN agent_jobs.question_answers q ON q.job_id = j.job_id
        AND q.receipt_ref = j.validation_receipt_ref
        WHERE j.job_id = p_job AND j.job_type = 'AnswerManagerQuestion'
        AND j.trusted_context->>'actor_id' = p_actor
        AND j.trusted_context->>'organization_version' = p_org
        AND j.trusted_context->>'policy_version' = p_policy
        $function$;

        CREATE OR REPLACE FUNCTION agent_jobs.read_product_question_history(p_actor text,p_org text,p_policy text,
        p_before_at timestamptz,p_before_job text,p_limit int)
        RETURNS TABLE(job_id text,created_at timestamptz,trusted_context jsonb)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog AS $history$
        SELECT j.job_id,j.created_at,j.trusted_context
        FROM agent_jobs.jobs j
        WHERE j.job_type='AnswerManagerQuestion' AND j.run_id IS NULL
        AND j.trusted_context->>'question_run_id' IS NULL
        AND j.trusted_context->>'actor_id'=p_actor
        AND j.trusted_context->>'organization_version'=p_org
        AND j.trusted_context->>'policy_version'=p_policy
        AND ((p_before_at IS NULL AND p_before_job IS NULL)
        OR j.created_at<p_before_at OR (j.created_at=p_before_at
        AND j.job_id COLLATE "C"<p_before_job COLLATE "C"))
        AND p_limit BETWEEN 1 AND 51
        ORDER BY j.created_at DESC,j.job_id COLLATE "C" DESC
        LIMIT greatest(0,least(coalesce(p_limit,0),51))
        $history$;
        """);
}
