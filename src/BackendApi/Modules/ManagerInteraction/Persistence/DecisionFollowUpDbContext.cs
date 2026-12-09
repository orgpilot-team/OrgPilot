using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using OrgPilot.BackendApi.Modules.ManagerInteraction.Persistence.Models;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed class DecisionFollowUpDbContext(DbContextOptions<DecisionFollowUpDbContext> options)
    : DbContext(options)
{
    // Map the schema without changing the SQL-based execution and security protocol.
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Conventions.Remove(typeof(ForeignKeyIndexConvention));

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        DecisionSchemaMapping.Configure(modelBuilder);

    internal static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection, postgres =>
            postgres.MigrationsHistoryTable("__DecisionFollowUpMigrationsHistory", "foundation"));
}
