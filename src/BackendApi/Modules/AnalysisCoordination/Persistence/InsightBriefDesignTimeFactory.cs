using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination;

public sealed class InsightBriefDesignTimeFactory : IDesignTimeDbContextFactory<InsightBriefDbContext>
{
    public InsightBriefDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Product")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Product for migration tooling.");
        var options = new DbContextOptionsBuilder<InsightBriefDbContext>();
        InsightBriefDbContext.Configure(options, connection);
        return new(options.Options);
    }
}
