using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction.Migrations;

[DbContext(typeof(DecisionFollowUpDbContext))]
internal sealed class DecisionFollowUpModelSnapshot : ModelSnapshot
{
    // This is the frozen adoption baseline, not the mutable runtime model.
    protected override void BuildModel(ModelBuilder modelBuilder) => DecisionHistoryIndexModel.BuildBaseline(modelBuilder);
}
