using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

// Backend-owned report analysis state depends on Worker-owned occurrence keys.
public sealed class InsightBriefDbContext(DbContextOptions<InsightBriefDbContext> options) : DbContext(options)
{
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Conventions.Remove(typeof(ForeignKeyIndexConvention));

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        ReportSchemaMapping.Configure(modelBuilder);

    internal static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection, postgres => postgres.MigrationsHistoryTable("__InsightBriefMigrationsHistory", "foundation"));
}
