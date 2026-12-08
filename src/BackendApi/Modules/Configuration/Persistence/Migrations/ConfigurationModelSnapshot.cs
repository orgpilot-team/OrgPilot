using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace OrgPilot.BackendApi.Modules.Configuration.Migrations;

[DbContext(typeof(ConfigurationDbContext))]
internal sealed class ConfigurationModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder) => ConfigurationBootstrapSchemaModel.BuildBaseline(modelBuilder);
}
