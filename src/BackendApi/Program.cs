using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Localization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OpenTelemetry.Trace;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.BackendApi.Modules.PublicationDelivery;
using OrgPilot.BackendApi.Modules.RunControl;
using OrgPilot.ChartPresentation.Validation;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Configuration;
using OrgPilot.Foundation.Observability;
using OrgPilot.Foundation.Persistence;

if (args is ["--health-check"])
{
    // A separate, one-shot HTTP probe for the development container health check.
    var probeBuilder = Host.CreateApplicationBuilder();
    probeBuilder.Services.AddHttpClient();
    using var probeHost = probeBuilder.Build();
    using var client = probeHost.Services.GetRequiredService<IHttpClientFactory>().CreateClient();
    client.Timeout = TimeSpan.FromSeconds(3);
    try
    {
        using var response = await client.GetAsync("http://127.0.0.1:8080/health/ready");
        return response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (HttpRequestException)
    {
        return 1;
    }
    catch (OperationCanceledException)
    {
        return 1;
    }
}

var migrate = args is ["--migrate"];
var migrateReportAnalysis = args is ["--migrate-report-analysis"];
var builder = WebApplication.CreateBuilder(migrate || migrateReportAnalysis ? [] : args);
builder.Services.AddFoundationObservability(builder.Logging, builder.Configuration,
    migrate || migrateReportAnalysis ? "orgpilot-database-migrate" : "orgpilot-backend-api", tracing => tracing.AddAspNetCoreInstrumentation());
builder.Services.AddFoundationPersistence(builder.Configuration);
var chartPolicy = builder.Configuration.GetSection("ChartPresentation").Get<ChartPolicy>() ?? new ChartPolicy();
chartPolicy.Validate();
builder.Services.AddSingleton(chartPolicy);
var maximumAdHocPlanCost = builder.Configuration.GetValue<decimal>("ScopedQuery:MaximumAdHocPlanCost", 10_000);
ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumAdHocPlanCost);
var productConnection = builder.Configuration.GetConnectionString("Product")!;
builder.Services.AddDbContext<ConfigurationDbContext>(options => ConfigurationDbContext.Configure(options, productConnection));
builder.Services.AddSingleton<IKpiVersionCatalog>(new PostgreSqlKpiCatalog(productConnection));
builder.Services.AddSingleton(services => new PostgreSqlThresholdRegistry(productConnection,
    services.GetRequiredService<IKpiVersionCatalog>()));
builder.Services.AddSingleton(services => new PostgreSqlManagedKpiRegistry(productConnection,
    services.GetRequiredService<IKpiVersionCatalog>()));
builder.Services.AddScoped<ConfigurationValidator>();
builder.Services.AddScoped<IConfigurationStore, ConfigurationStore>();
builder.Services.AddScoped<ConfigurationVersionReader>();
builder.Services.AddScoped<SharedVisualizationReader>();
builder.Services.AddScoped<IConfigurationVersionReader>(services => services.GetRequiredService<ConfigurationVersionReader>());
builder.Services.AddScoped<ISharedVisualizationReader>(services => services.GetRequiredService<SharedVisualizationReader>());
builder.Services.AddSingleton<IManagedKpiRegistry>(services => services.GetRequiredService<PostgreSqlManagedKpiRegistry>());
builder.Services.AddSingleton<IOperationalThresholdRegistry>(services => services.GetRequiredService<PostgreSqlThresholdRegistry>());

if (migrateReportAnalysis)
{
    builder.Services.AddDbContext<InsightBriefDbContext>(options => InsightBriefDbContext.Configure(options, productConnection));
    await using var migrationApp = builder.Build();
    await using var scope = migrationApp.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<InsightBriefDbContext>().Database.MigrateAsync();
    migrationApp.Logger.LogInformation("Report analysis migrations are applied.");
    return 0;
}

if (migrate)
{
    // Only the dedicated migration process receives schema-owner credentials.
    builder.Services.AddDbContext<ReplayDbContext>(options => ReplayDbContext.Configure(options, productConnection));
    builder.Services.AddDbContext<AccessDbContext>(options => AccessDbContext.Configure(options, productConnection));
    builder.Services.AddDbContext<AgentJobDbContext>(options => AgentJobDbContext.Configure(options, productConnection));
    builder.Services.AddDbContext<DecisionFollowUpDbContext>(options =>
        DecisionFollowUpDbContext.Configure(options, productConnection));
    await using var migrationApp = builder.Build();
    await using var scope = migrationApp.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<FoundationDbContext>();
    await db.Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<ConfigurationDbContext>().Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<ReplayDbContext>().Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<AccessDbContext>().Database.MigrateAsync();
    var agentJobs = scope.ServiceProvider.GetRequiredService<AgentJobDbContext>();
    await agentJobs.Database.MigrateAsync();
    // Configuration is applied only by the trusted migration process, not the model runtime.
    var dailyBudget = builder.Configuration.GetValue<decimal>("ModelBudget:DailyUsd");
    if (dailyBudget is < 0 or > 5)
    {
        throw new InvalidOperationException("ModelBudget:DailyUsd must be between zero and the approved USD 5 cap.");
    }

    await agentJobs.Database.ExecuteSqlInterpolatedAsync($"""
        UPDATE agent_jobs.model_budget_policy SET daily_usd={dailyBudget} WHERE id=1
        """);
    await scope.ServiceProvider.GetRequiredService<DecisionFollowUpDbContext>().Database.MigrateAsync();
    migrationApp.Logger.LogInformation("Foundation migrations are applied.");
    return 0;
}

builder.Services.AddKeyedSingleton("agent-jobs", (_, _) => NpgsqlDataSource.Create(productConnection));
builder.Services.AddSingleton<IAgentJobRepository>(services =>
    new PostgreSqlAgentJobRepository(services.GetRequiredKeyedService<NpgsqlDataSource>("agent-jobs")));
builder.Services.AddScoped<AgentRuntimeGateway>();
builder.Services.AddScoped(services => new PostgreSqlReportReviewStore(
    services.GetRequiredKeyedService<NpgsqlDataSource>("agent-jobs")));
builder.Services.AddHostedService<AgentJobReconciler>();

builder.Services.AddProtectedArchive(builder.Configuration);
builder.Services.AddScoped<ArchivedDocumentParser>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<AccessPolicy>();
builder.Services.AddKeyedSingleton("scoped-evidence", (_, _) => NpgsqlDataSource.Create(productConnection));
if (ProductReplaySelection.Bind(builder.Configuration, builder.Environment.IsDevelopment()) is { } productReplay)
{
    builder.Services.AddScoped(services => new ProductReplayContext(
        services.GetRequiredKeyedService<NpgsqlDataSource>("scoped-evidence"), productReplay,
        services.GetRequiredService<ConfigurationVersionReader>(), builder.Configuration,
        services.GetRequiredService<TimeProvider>()));
}
builder.Services.AddScoped(services => new PostgreSqlDecisionFollowUpStore(
    services.GetRequiredKeyedService<NpgsqlDataSource>("scoped-evidence")));
builder.Services.AddScoped<DecisionFollowUpService>();
builder.Services.AddScoped<DecisionImpactService>();
builder.Services.AddScoped(services => new PostgreSqlSignalDispositionStore(
    services.GetRequiredKeyedService<NpgsqlDataSource>("scoped-evidence")));
builder.Services.AddScoped<SignalDispositionService>();
builder.Services.AddScoped(services => new PostgreSqlQuestionStore(
    services.GetRequiredKeyedService<NpgsqlDataSource>("agent-jobs")));
builder.Services.AddScoped<IQuestionStore>(services => services.GetRequiredService<PostgreSqlQuestionStore>());
builder.Services.AddScoped<InteractiveQuestionService>();
builder.Services.AddScoped(services => new PostgreSqlDocumentStore(
    services.GetRequiredKeyedService<NpgsqlDataSource>("agent-jobs")));
builder.Services.AddScoped<DocumentProcessingRunner>();
builder.Services.AddScoped<IReportDecisionProposals>(services => new ReportDecisionProposals(
    services.GetRequiredKeyedService<NpgsqlDataSource>("agent-jobs"),
    services.GetRequiredService<ReportEvidenceService>(), services.GetRequiredService<IPublishedReportReadPort>(),
    services.GetRequiredService<ReportPresentationService>()));
builder.Services.AddScoped(services =>
    new PostgreSqlScopedQuery(services.GetRequiredKeyedService<NpgsqlDataSource>("scoped-evidence"),
        services.GetService<ProductReplayContext>(), maximumAdHocPlanCost));
builder.Services.AddScoped<IScopedQueryPort>(services => services.GetRequiredService<PostgreSqlScopedQuery>());
builder.Services.AddScoped<IAdHocEvidenceQueryPort>(services => services.GetRequiredService<PostgreSqlScopedQuery>());
builder.Services.AddScoped<INativeKpiEvidencePort>(services => services.GetRequiredService<PostgreSqlScopedQuery>());
builder.Services.AddScoped<IQuestionEvidencePort>(services => services.GetRequiredService<PostgreSqlScopedQuery>());
builder.Services.AddScoped<IDashboardEvidencePort>(services => services.GetRequiredService<PostgreSqlScopedQuery>());
builder.Services.AddScoped<IPublishedReportReadPort>(services => services.GetRequiredService<PostgreSqlScopedQuery>());
builder.Services.AddScoped<IReportEvidencePort>(services => services.GetRequiredService<PostgreSqlScopedQuery>());
builder.Services.AddScoped<ICommandReceiptPort>(services => services.GetRequiredService<PostgreSqlScopedQuery>());
builder.Services.AddScoped<IAuditStore>(services =>
    new PostgreSqlAuditStore(services.GetRequiredKeyedService<NpgsqlDataSource>("scoped-evidence")));
builder.Services.AddScoped<IPinnedArchivePort>(services => services.GetRequiredService<PostgreSqlScopedQuery>());
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<CommandAuthorizationService>();
builder.Services.AddScoped<ArchiveEvidenceService>();
builder.Services.AddScoped<ScopedEvidenceService>();
builder.Services.AddScoped<AdHocEvidenceService>();
builder.Services.AddScoped<ScopedQuestionAnswerService>();
builder.Services.AddScoped<ReportEvidenceService>();
builder.Services.AddScoped<ReportPresentationService>();
builder.Services.AddScoped<ProductDashboardService>();
builder.Services.AddScoped<ProductAdditionalKpiService>();
builder.Services.AddScoped<AgentReportEvidenceService>();
builder.Services.AddScoped(services => new PostgreSqlAnalysisInputStore(
    services.GetRequiredKeyedService<NpgsqlDataSource>("agent-jobs")));
builder.Services.AddScoped<ReportAnalysisContextService>();
builder.Services.AddScoped(services => new PostgreSqlSupplementaryEvidenceStore(
    services.GetRequiredKeyedService<NpgsqlDataSource>("agent-jobs")));
builder.Services.AddScoped<ReportSupplementaryEvidenceService>();
builder.Services.AddScoped<ReportAnalysisValidator>();
builder.Services.AddScoped(services => new PostgreSqlAnalysisAcceptanceStore(
    services.GetRequiredKeyedService<NpgsqlDataSource>("agent-jobs")));
builder.Services.AddScoped(services => new PostgreSqlReportGenerationStore(
    services.GetRequiredKeyedService<NpgsqlDataSource>("agent-jobs")));
builder.Services.AddScoped(services => new PostgreSqlReportWriterStore(
    services.GetRequiredKeyedService<NpgsqlDataSource>("agent-jobs")));
builder.Services.AddScoped<ReportWriterService>();
builder.Services.AddScoped<WriterEvidenceAuthorization>();
builder.Services.AddScoped(services => new PostgreSqlScheduledReportStore(
    services.GetRequiredKeyedService<NpgsqlDataSource>("agent-jobs")));
builder.Services.AddScoped<IReportPublicationStore>(services => new PostgreSqlReportPublicationStore(
    services.GetRequiredKeyedService<NpgsqlDataSource>("agent-jobs")));
builder.Services.AddScoped<ReportPublisher>();
builder.Services.AddScoped<ScheduledReportCompletion>();
builder.Services.AddScoped<ScheduledReportRecovery>();
builder.Services.AddSingleton<SubmissionSchemas>(_ => new(builder.Configuration["DATA_DIR"]
    ?? throw new InvalidOperationException("DATA_DIR is required for submission export.")));
builder.Services.AddSingleton<SubmissionDirectory>(_ => new(builder.Configuration["OUTPUT_DIR"]
    ?? throw new InvalidOperationException("OUTPUT_DIR is required for submission export.")));
builder.Services.AddScoped<ISubmissionReceiptStore>(services => new PostgreSqlSubmissionReceiptStore(
    services.GetRequiredKeyedService<NpgsqlDataSource>("agent-jobs")));
builder.Services.AddScoped<SubmissionExporter>();
var productLogin = builder.AddProductLogin();
if (!productLogin)
{
    builder.Services.AddSingleton<IManagerIdentityResolver>(ManagerIdentityConfiguration.Bind(builder.Configuration));
}
// Malformed Minimal API input is a client error in every environment.
// In Development the framework otherwise throws BadHttpRequestException, which
// the generic exception handler can translate to 500 before the handler executes.
builder.Services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(options =>
    options.ThrowOnBadRequest = false);
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddOpenApi("web-v1", options =>
{
    options.ShouldInclude = description => description.ActionDescriptor.EndpointMetadata
        .OfType<IEndpointNameMetadata>().Any(metadata => WebProductOperations.Contains(metadata.EndpointName));
    options.AddSchemaTransformer(WebProductSchemas.TransformAsync);
});
builder.Services.AddHealthChecks().AddCheck<DatabaseReadinessCheck>("postgresql", tags: ["ready"]);
var replayKey = builder.Configuration["Replay:ControlKey"];
if (!string.IsNullOrWhiteSpace(replayKey))
{
    builder.Services.AddLocalization();
    builder.AddReplayControl(productConnection, replayKey);
}

var app = builder.Build();
if (app.Environment.IsProduction())
{
    app.UseHsts();
    var formTargets = productLogin
        ? $"'self' {new Uri(app.Services.GetRequiredService<ProductLoginOptions>().Issuer).GetLeftPart(UriPartial.Authority)}"
        : "'self'";
    app.Use(async (context, next) =>
    {
        context.Response.Headers["Content-Security-Policy"] =
            "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; " +
            "img-src 'self' data:; font-src 'self' data:; connect-src 'self'; " +
            $"base-uri 'none'; object-src 'none'; frame-ancestors 'none'; form-action {formTargets}";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["X-Frame-Options"] = "DENY";
        context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        await next(context);
    });
}
app.UseExceptionHandler();
if (productLogin || !string.IsNullOrWhiteSpace(replayKey))
{
    app.UseAuthentication();
    app.UseAuthorization();
}
if (productLogin)
{
    app.MapProductLogin();
}
if (!string.IsNullOrWhiteSpace(replayKey))
{
    app.UseRequestLocalization(options =>
    {
        options.SetDefaultCulture("en").AddSupportedCultures("en").AddSupportedUICultures("en", "fa");
        options.RequestCultureProviders = [new AcceptLanguageHeaderRequestCultureProvider()];
        options.ApplyCurrentCultureToResponseHeaders = true;
    });
    app.MapReplayControl();
}
if (app.Environment.IsDevelopment())
    app.MapOpenApi();

app.MapReportAnalysis();
app.MapReportWriter();
app.MapQuestionRuntime();
app.MapDocumentRuntime();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

await app.RunAsync();
return 0;
