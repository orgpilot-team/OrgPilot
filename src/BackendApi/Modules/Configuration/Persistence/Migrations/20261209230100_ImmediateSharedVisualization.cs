using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.Configuration.Migrations;

[DbContext(typeof(ConfigurationDbContext))]
[Migration("20261209230100_ImmediateSharedVisualization")]
public sealed class ImmediateSharedVisualization : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint("CK_candidates_EffectiveDay","candidates","configuration");
        migrationBuilder.AddCheckConstraint("CK_candidates_EffectiveDay","candidates",
            SharedVisualizationSchema.EffectiveDayConstraint,"configuration");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // A rollback must not erase approved presentation history. Refuse when
        // a product has used the new capability; forward repair is required.
        migrationBuilder.Sql("""
            DO $body$ BEGIN
                IF EXISTS (SELECT 1 FROM configuration.candidates WHERE "Kind"=3) THEN
                    RAISE EXCEPTION 'Shared visualization history prevents destructive downgrade';
                END IF;
            END $body$;
            """);
        migrationBuilder.DropCheckConstraint("CK_candidates_EffectiveDay","candidates","configuration");
        migrationBuilder.AddCheckConstraint("CK_candidates_EffectiveDay","candidates",
            "(\"SubmittedDay\" >= 1 AND \"EffectiveDay\" = \"SubmittedDay\" + 1 AND \"CommandId\" <> 'bootstrap:initial-organization') OR (\"SubmittedDay\" = 0 AND \"EffectiveDay\" = 1 AND \"Kind\" = 1 AND \"Key\" = 'ORG' AND \"CommandId\" = 'bootstrap:initial-organization')","configuration");
    }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildModel(modelBuilder);

    internal static void BuildModel(ModelBuilder modelBuilder)
    {
        ConfigurationBootstrapSchemaModel.BuildBaseline(modelBuilder);
        modelBuilder.Entity("OrgPilot.BackendApi.Modules.Configuration.ConfigurationRow", entity =>
            entity.ToTable("candidates","configuration",table =>
                table.HasCheckConstraint("CK_candidates_EffectiveDay",SharedVisualizationSchema.EffectiveDayConstraint)));
    }
}
