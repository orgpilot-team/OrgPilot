using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination;

// Backend owns the schema; PostgreSQL statements will enforce the cross-process job protocol.
public sealed class AgentJobDbContext(DbContextOptions<AgentJobDbContext> options) : DbContext(options)
{
    // Map the schema without changing the SQL-based execution and security protocol.
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Conventions.Remove(typeof(ForeignKeyIndexConvention));

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        AgentSchemaMapping.Configure(modelBuilder);

    internal static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection, postgres => postgres.MigrationsHistoryTable("__AgentJobMigrationsHistory", "foundation"));
}
