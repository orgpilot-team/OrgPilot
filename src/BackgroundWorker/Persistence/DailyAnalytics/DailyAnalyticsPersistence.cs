using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OrgPilot.ChartPresentation.Validation;
using OrgPilot.BackgroundWorker.Modules.DecisionEffects;
using OrgPilot.BackgroundWorker.Modules.Reporting;
using OrgPilot.BackgroundWorker.Modules.Workflows;

namespace OrgPilot.BackgroundWorker.Persistence;

public static class DailyAnalyticsPersistence
{
    public static IServiceCollection AddDailyAnalyticsProcessing(this IServiceCollection services, string connection)
    {
        services.TryAddSingleton(new ChartPolicy());
        services.AddLogging();
        return services.AddDbContext<DailyAnalyticsDbContext>(options => Configure(options, connection))
            .AddSingleton<IApprovedReportConfigurationReader>(new ApprovedReportConfigurationReader(connection))
            .AddSingleton<IScopedEvidenceProjectionStore>(new ScopedEvidenceProjectionStore(connection))
            .AddSingleton<IDecisionEffectStore>(new PostgreSqlDecisionEffectStore(connection))
            .AddScoped<DecisionEffectRun>()
            .AddScoped<DecisionHistoryReader>()
            .AddScoped<PinnedWorkflowInputsReader>()
            .AddScoped<IDailyAnalyticsRunStore, DailyAnalyticsRunStore>()
            .AddScoped<DailyAnalyticsProcessor>();
    }

    internal static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection, postgres => postgres.MigrationsHistoryTable("__DailyAnalyticsMigrationsHistory", "foundation"));
}
