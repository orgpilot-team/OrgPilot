using Microsoft.EntityFrameworkCore;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination;

// Backend-owned report analysis state depends on Worker-owned occurrence keys.
public sealed class InsightBriefDbContext(DbContextOptions<InsightBriefDbContext> options) : DbContext(options)
{
    internal static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection, postgres => postgres.MigrationsHistoryTable("__InsightBriefMigrationsHistory", "foundation"));
}
