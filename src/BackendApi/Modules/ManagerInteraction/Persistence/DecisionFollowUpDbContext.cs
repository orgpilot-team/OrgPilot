using Microsoft.EntityFrameworkCore;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed class DecisionFollowUpDbContext(DbContextOptions<DecisionFollowUpDbContext> options)
    : DbContext(options)
{
    internal static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection, postgres =>
            postgres.MigrationsHistoryTable("__DecisionFollowUpMigrationsHistory", "foundation"));
}
