using Microsoft.EntityFrameworkCore;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination;

// Backend owns the schema; PostgreSQL statements will enforce the cross-process job protocol.
public sealed class AgentJobDbContext(DbContextOptions<AgentJobDbContext> options) : DbContext(options)
{
    internal static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection, postgres => postgres.MigrationsHistoryTable("__AgentJobMigrationsHistory", "foundation"));
}
