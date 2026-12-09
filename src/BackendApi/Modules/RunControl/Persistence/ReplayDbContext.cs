using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using OrgPilot.BackendApi.Modules.RunControl.Persistence.Models;

namespace OrgPilot.BackendApi.Modules.RunControl;

// Run control uses PostgreSQL statements for lease concurrency. EF owns the schema migration history.
public sealed class ReplayDbContext(DbContextOptions<ReplayDbContext> options) : DbContext(options)
{
    // Map the schema without changing the SQL-based execution and security protocol.
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Conventions.Remove(typeof(ForeignKeyIndexConvention));

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        ReplaySchemaMapping.Configure(modelBuilder);

    internal static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection, postgres => postgres.MigrationsHistoryTable("__ReplayMigrationsHistory", "foundation"));
}
