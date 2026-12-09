using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.Configuration.Migrations;

[DbContext(typeof(ConfigurationDbContext))]
[Migration("20261209220000_ApprovedKpiAvailability")]
public sealed class ApprovedKpiAvailability : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE OR REPLACE VIEW configuration.approved_versions AS
            SELECT c."Id", c."Kind", c."Key", c."EffectiveDay", c."CommandId", a."ApprovedDay",
                CASE WHEN c."Kind" = 0 THEN (c."PayloadJson"::jsonb)->>'DefinitionVersion' END AS "DefinitionId",
                CASE WHEN c."Kind" = 0 AND (c."CommandId" LIKE 'product:threshold:%' OR c."CommandId" LIKE 'product:kpi:%' OR c."CommandId" LIKE 'product:availability:%')
                    THEN (c."PayloadJson"::jsonb)->>'ThresholdProof' END AS "ThresholdProof",
                CASE WHEN c."Kind" = 0 AND c."CommandId" LIKE 'product:availability:%'
                    THEN (c."PayloadJson"::jsonb->>'Disabled')::boolean ELSE false END AS "Disabled"
            FROM configuration.candidates c JOIN configuration.approvals a ON a."CandidateId" = c."Id";
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP VIEW configuration.approved_versions;
        CREATE VIEW configuration.approved_versions AS
            SELECT c."Id", c."Kind", c."Key", c."EffectiveDay", c."CommandId", a."ApprovedDay",
                CASE WHEN c."Kind" = 0 THEN (c."PayloadJson"::jsonb)->>'DefinitionVersion' END AS "DefinitionId",
                CASE WHEN c."Kind" = 0 AND (c."CommandId" LIKE 'product:threshold:%' OR c."CommandId" LIKE 'product:kpi:%')
                    THEN (c."PayloadJson"::jsonb)->>'ThresholdProof' END AS "ThresholdProof"
            FROM configuration.candidates c JOIN configuration.approvals a ON a."CandidateId" = c."Id";
        GRANT SELECT ON configuration.approved_versions TO orgpilot_worker;
        """);
}
