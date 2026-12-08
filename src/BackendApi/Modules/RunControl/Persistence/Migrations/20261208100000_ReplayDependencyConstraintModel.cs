using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.RunControl.Migrations;

[DbContext(typeof(ReplayDbContext))]
[Migration("20261208100000_ReplayDependencyConstraintModel")]
public sealed class ReplayDependencyConstraintModel : Migration
{
    // PostgreSQL already uses dependencies_check. Correct only the adopted metadata.
    protected override void Up(MigrationBuilder migrationBuilder)
    {
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildBaseline(modelBuilder);

    internal static void BuildBaseline(ModelBuilder modelBuilder)
    {
        ReplaySchemaModel.BuildBaseline(modelBuilder);
        modelBuilder.Entity("OrgPilot.BackendApi.Modules.RunControl.Persistence.Models.ReplayDependenciesRow", entity =>
        {
            entity.Metadata.RemoveCheckConstraint("dependencies_prerequisite_check");
            entity.ToTable("dependencies", "run_control", table =>
                table.HasCheckConstraint("dependencies_check", "stage <> prerequisite"));
        });
    }
}
