using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination;

public sealed class AgentJobDesignTimeFactory : IDesignTimeDbContextFactory<AgentJobDbContext>
{
    public AgentJobDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Product")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Product for migration tooling.");
        var options = new DbContextOptionsBuilder<AgentJobDbContext>();
        AgentJobDbContext.Configure(options, connection);
        return new(options.Options);
    }
}
