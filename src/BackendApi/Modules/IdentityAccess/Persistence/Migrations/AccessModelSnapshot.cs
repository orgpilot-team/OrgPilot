using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace OrgPilot.BackendApi.Modules.IdentityAccess.Migrations;

[DbContext(typeof(AccessDbContext))]
internal sealed class AccessModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder) => WorkflowControlProjectionSchema.BuildModel(modelBuilder);
}
