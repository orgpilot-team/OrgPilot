using Microsoft.EntityFrameworkCore;

namespace OrgPilot.BackendApi.Modules.RunControl;

// Run control uses PostgreSQL statements for lease concurrency. EF owns the schema migration history.
public sealed class ReplayDbContext(DbContextOptions<ReplayDbContext> options) : DbContext(options)
{
    internal static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection, postgres => postgres.MigrationsHistoryTable("__ReplayMigrationsHistory", "foundation"));
}
