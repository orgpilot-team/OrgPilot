using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OrgPilot.BackgroundWorker.Persistence;

public sealed class DailyAnalyticsDesignTimeFactory : IDesignTimeDbContextFactory<DailyAnalyticsDbContext>
{
    public DailyAnalyticsDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Product")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Product for migration tooling.");
        var options = new DbContextOptionsBuilder<DailyAnalyticsDbContext>();
        DailyAnalyticsPersistence.Configure(options, connection);
        return new(options.Options);
    }
}
