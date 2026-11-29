using Microsoft.EntityFrameworkCore;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackgroundWorker.Persistence;

public static class SnapshotKpiPersistence
{
    public static IServiceCollection AddSnapshotKpiPersistence(this IServiceCollection services, string connection) =>
        services.AddDbContext<SnapshotKpiDbContext>(options => Configure(options, connection));

    public static IServiceCollection AddDailyKpiProcessing(this IServiceCollection services, string connection) =>
        services.AddSnapshotKpiPersistence(connection)
            .AddScoped<IngestionCoordinator>().AddScoped<IIngestionBatchStore, IngestionBatchStore>()
            .AddScoped<ISnapshotStore, SnapshotStore>().AddScoped<IKpiRegistry, KpiRegistry>()
            .AddSingleton<IKpiVersionCatalog>(new PostgreSqlKpiCatalog(connection))
            .AddSingleton<IKpiReadQuery>(new PostgreSqlKpiQuery(connection))
            .AddSingleton(new ActiveConfigurationReader(connection))
            .AddScoped<KpiCalculator>()
            .AddScoped<DailyKpiProcessor>();

    internal static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection, postgres => postgres.MigrationsHistoryTable("__SnapshotKpiMigrationsHistory", "foundation"));
}
