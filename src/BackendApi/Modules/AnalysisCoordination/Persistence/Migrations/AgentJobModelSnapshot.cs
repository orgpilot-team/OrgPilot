using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Migrations;

[DbContext(typeof(AgentJobDbContext))]
internal sealed class AgentJobModelSnapshot : ModelSnapshot
{
    // This is the frozen adoption baseline, not the mutable runtime model.
    protected override void BuildModel(ModelBuilder modelBuilder) => AgentJobSchemaModel.BuildBaseline(modelBuilder);
}
