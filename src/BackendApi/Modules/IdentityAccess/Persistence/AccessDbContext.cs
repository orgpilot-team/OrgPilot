using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using OrgPilot.BackendApi.Modules.IdentityAccess.Persistence.Models;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed class AccessDbContext(DbContextOptions<AccessDbContext> options) : DbContext(options)
{
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Conventions.Remove(typeof(ForeignKeyIndexConvention));

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        AccessSchemaMapping.Configure(modelBuilder);

    internal static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection, postgres => postgres.MigrationsHistoryTable("__AccessMigrationsHistory", "foundation"));
}
