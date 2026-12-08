using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace OrgPilot.BackendApi.Modules.RunControl.Migrations;

[DbContext(typeof(ReplayDbContext))]
internal sealed class ReplayModelSnapshot : ModelSnapshot
{
    // This is the frozen adoption baseline, not the mutable runtime model.
    protected override void BuildModel(ModelBuilder modelBuilder) => ReplayDependencyConstraintModel.BuildBaseline(modelBuilder);
}
