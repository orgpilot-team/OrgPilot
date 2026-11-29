using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OrgPilot.BackendApi.Modules.RunControl;

public sealed class ReplayDesignTimeFactory : IDesignTimeDbContextFactory<ReplayDbContext>
{
    public ReplayDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Product")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Product for migration tooling.");
        var options = new DbContextOptionsBuilder<ReplayDbContext>();
        ReplayDbContext.Configure(options, connection);
        return new(options.Options);
    }
}
