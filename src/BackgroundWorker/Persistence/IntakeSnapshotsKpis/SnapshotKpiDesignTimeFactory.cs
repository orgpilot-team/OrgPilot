using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OrgPilot.BackgroundWorker.Persistence;

public sealed class SnapshotKpiDesignTimeFactory : IDesignTimeDbContextFactory<SnapshotKpiDbContext>
{
    public SnapshotKpiDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Product")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Product for migration tooling.");
        var options = new DbContextOptionsBuilder<SnapshotKpiDbContext>();
        SnapshotKpiPersistence.Configure(options, connection);
        return new(options.Options);
    }
}
