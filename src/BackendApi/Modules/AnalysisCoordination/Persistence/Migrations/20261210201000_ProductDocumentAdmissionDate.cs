using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Migrations;

[DbContext(typeof(AgentJobDbContext))]
[Migration("20261210201000_ProductDocumentAdmissionDate")]
public sealed class ProductDocumentAdmissionDate : Migration
{
    // Expose only the immutable admission timestamp of a currently leased,
    // authorized product document. Historical replay dates remain unchanged.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION agent_jobs.read_product_document_admitted_at(p_job text,p_attempt int,p_token uuid)
        RETURNS timestamptz LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $body$
        DECLARE j agent_jobs.jobs%ROWTYPE;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeDocument' OR j.run_id IS NOT NULL
                OR agent_jobs.read_document_input(p_job,p_attempt,p_token) IS NULL THEN
                RETURN NULL;
            END IF;
            RETURN j.created_at;
        END
        $body$;
        REVOKE ALL ON FUNCTION agent_jobs.read_product_document_admitted_at(text,int,uuid) FROM PUBLIC,orgpilot_agent_runtime;
        GRANT EXECUTE ON FUNCTION agent_jobs.read_product_document_admitted_at(text,int,uuid) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION agent_jobs.read_product_document_admitted_at(text,int,uuid);
        """);
}
