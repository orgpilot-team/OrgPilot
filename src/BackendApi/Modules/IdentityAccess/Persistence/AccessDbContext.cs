using Microsoft.EntityFrameworkCore;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed class AccessDbContext(DbContextOptions<AccessDbContext> options) : DbContext(options)
{
    internal static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection, postgres => postgres.MigrationsHistoryTable("__AccessMigrationsHistory", "foundation"));
}
