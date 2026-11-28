using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackgroundWorker.Persistence;

public static class Stage2Persistence
{
    public static IServiceCollection AddStage2Persistence(this IServiceCollection services, string connection) =>
        services.AddDbContext<Stage2DbContext>(options => Configure(options, connection));

    public static IServiceCollection AddStage2Processing(this IServiceCollection services, string connection) =>
        services.AddStage2Persistence(connection)
            .AddScoped<IngestionCoordinator>().AddScoped<IIngestionBatchStore, IngestionBatchStore>()
            .AddScoped<ISnapshotStore, SnapshotStore>().AddScoped<IKpiRegistry, KpiRegistry>()
            .AddSingleton<IKpiVersionCatalog>(new PostgreSqlKpiCatalog(connection))
            .AddSingleton<IKpiReadQuery>(new PostgreSqlKpiQuery(connection))
            .AddSingleton(new ActiveConfigurationReader(connection))
            .AddScoped<KpiCalculator>()
            .AddScoped<Stage2DayProcessor>();

    internal static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection, postgres => postgres.MigrationsHistoryTable("__Stage2MigrationsHistory", "foundation"));
}

public sealed class Stage2DesignTimeFactory : IDesignTimeDbContextFactory<Stage2DbContext>
{
    public Stage2DbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Product")
            ?? throw new InvalidOperationException("Set ConnectionStrings__Product for migration tooling.");
        var options = new DbContextOptionsBuilder<Stage2DbContext>();
        Stage2Persistence.Configure(options, connection);
        return new(options.Options);
    }
}
