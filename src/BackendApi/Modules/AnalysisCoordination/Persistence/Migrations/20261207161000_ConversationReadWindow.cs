using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Migrations;

[DbContext(typeof(AgentJobDbContext))]
[Migration("20261207161000_ConversationReadWindow")]
public sealed class ConversationReadWindow : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION agent_jobs.load_conversation(p_job text, p_attempt int, p_token uuid, p_limit int)
        RETURNS TABLE (turn_id text, validation_receipt_ref text, role text, content text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE selected agent_jobs.jobs%ROWTYPE;
        BEGIN
            selected := agent_jobs.current_attempt(p_job, p_attempt, p_token);
            IF selected.job_id IS NULL THEN
                RAISE EXCEPTION 'Conversation lease is not current' USING ERRCODE = '55000';
            END IF;
            IF p_limit IS NULL OR p_limit NOT BETWEEN 1 AND 20 THEN
                RAISE EXCEPTION 'Invalid conversation history limit' USING ERRCODE = '22023';
            END IF;
            IF selected.job_type <> 'AnswerManagerQuestion'
                OR coalesce(length(selected.trusted_context->>'conversation_ref'),0) NOT BETWEEN 1 AND 500 THEN
                RAISE EXCEPTION 'No authorized conversation context' USING ERRCODE = '42501';
            END IF;
            RETURN QUERY
                SELECT recent.turn_id,recent.validation_receipt_ref,recent.role,recent.content
                FROM (
                    SELECT t.turn_id,t.validation_receipt_ref,t.role,t.content,t.ordinal
                    FROM agent_jobs.conversation_turns t
                    WHERE t.session_id = selected.trusted_context->>'conversation_ref'
                        AND t.manager_id = selected.trusted_context->>'actor_id'
                        AND t.scope_id = selected.trusted_context->>'scope_id'
                        AND t.scope_fingerprint = selected.trusted_context->>'scope_fingerprint'
                        AND t.organization_version = selected.trusted_context->>'organization_version'
                        AND t.policy_version = selected.trusted_context->>'policy_version'
                    ORDER BY t.ordinal DESC LIMIT p_limit
                ) recent ORDER BY recent.ordinal;
        END
        $function$;
        REVOKE ALL ON FUNCTION agent_jobs.load_conversation(text,int,uuid,int) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION agent_jobs.load_conversation(text,int,uuid,int) TO orgpilot_agent_runtime;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP FUNCTION agent_jobs.load_conversation(text,int,uuid,int);");
}
