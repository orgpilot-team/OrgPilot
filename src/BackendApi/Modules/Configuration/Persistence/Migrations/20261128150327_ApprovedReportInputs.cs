using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OrgPilot.BackendApi.Modules.Configuration.Migrations
{
    /// <inheritdoc />
    public partial class ApprovedReportInputs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE VIEW configuration.approved_report_inputs AS
                    SELECT c."Id", c."Kind", c."Key", c."EffectiveDay", a."ApprovedDay",
                        CASE WHEN c."Kind" = 1 THEN jsonb_build_object(
                            'Units', c."PayloadJson"::jsonb->'Units',
                            'Teams', c."PayloadJson"::jsonb->'Teams',
                            'Managers', c."PayloadJson"::jsonb->'Managers',
                            'Staff', '[]'::jsonb)::text ELSE c."PayloadJson" END AS "PayloadJson"
                    FROM configuration.candidates c
                    JOIN configuration.approvals a ON a."CandidateId" = c."Id"
                    WHERE c."Kind" IN (1, 2);
                GRANT SELECT ON configuration.approved_report_inputs TO orgpilot_worker;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW configuration.approved_report_inputs;");
        }
    }
}
