using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Migrations;

[DbContext(typeof(AgentJobDbContext))]
[Migration("20261204153000_AgentEvidenceBinding")]
public sealed class AgentEvidenceBinding : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION agent_jobs.read_leased_context(p_job text, p_attempt int, p_token uuid)
        RETURNS TABLE (job_id text, job_type text, input_context_ref text, trusted_context jsonb, trace_id text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE selected agent_jobs.jobs%ROWTYPE;
        BEGIN
            selected := agent_jobs.current_attempt(p_job, p_attempt, p_token);
            IF selected.job_id IS NULL THEN RETURN; END IF;
            RETURN QUERY SELECT selected.job_id, selected.job_type, selected.input_context_ref,
                selected.trusted_context, selected.trace_id;
        END
        $function$;

        REVOKE ALL ON FUNCTION agent_jobs.read_leased_context(text,int,uuid) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION agent_jobs.read_leased_context(text,int,uuid) TO orgpilot_api;

        ALTER TABLE scoped_evidence.read_receipts
            ADD COLUMN agent_job_id text,
            ADD COLUMN agent_attempt_number int,
            ADD CONSTRAINT read_receipts_agent_attempt_pair CHECK
                ((agent_job_id IS NULL) = (agent_attempt_number IS NULL)),
            ADD CONSTRAINT read_receipts_agent_attempt_fk FOREIGN KEY (agent_job_id, agent_attempt_number)
                REFERENCES agent_jobs.attempts(job_id,attempt_number);
        CREATE INDEX read_receipts_agent_attempt ON scoped_evidence.read_receipts(agent_job_id,agent_attempt_number)
            WHERE agent_job_id IS NOT NULL;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE scoped_evidence.read_receipts
            DROP COLUMN agent_job_id, DROP COLUMN agent_attempt_number;
        DROP FUNCTION agent_jobs.read_leased_context(text,int,uuid);
        """);
}
