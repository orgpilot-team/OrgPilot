using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction.Migrations;

[DbContext(typeof(DecisionFollowUpDbContext))]
[Migration("20261208093000_DecisionHistoryIndexModel")]
public sealed class DecisionHistoryIndexModel : Migration
{
    // The Worker RecordedDecisionEffects migration owns the historical DDL.
    protected override void Up(MigrationBuilder migrationBuilder) { }

    protected override void Down(MigrationBuilder migrationBuilder) { }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildBaseline(modelBuilder);

    internal static void BuildBaseline(ModelBuilder modelBuilder)
    {
        DecisionSchemaModel.BuildBaseline(modelBuilder);
        modelBuilder.Entity("OrgPilot.BackendApi.Modules.ManagerInteraction.Persistence.Models.DecisionHistoryRow", entity =>
        {
            entity.HasIndex("RecordedAt", "DecisionId", "Revision")
                .HasDatabaseName("decision_history_cutoff").IsDescending(false, false, true);
        });
    }
}
