using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Localization;
using Npgsql;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.PublicationDelivery;
using OrgPilot.BackendApi.Modules.RunControl.Resources;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackendApi.Modules.RunControl;

internal static class ReplayEndpoints
{
    public static void AddReplayControl(this WebApplicationBuilder builder, string productConnection, string key)
    {
        builder.Services.AddSingleton(new ReplayControlSignature(key));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(new ReplayDayBudget(builder.Environment.IsDevelopment()
            ? builder.Configuration.GetValue("Replay:DevelopmentDaySeconds", DurableJobPolicy.DaySeconds)
            : DurableJobPolicy.DaySeconds));
        builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(productConnection));
        builder.Services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, ReplayAuthenticationHandler>(
            ReplayAuthenticationHandler.SchemeName, _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<ReplayDataset>();
        builder.Services.AddScoped<IReplayRunStore, ReplayRunStore>();
        builder.Services.AddScoped<RunCoordinator>();
        builder.Services.AddScoped<ReplayOrganization>();
        builder.Services.AddScoped<EligibleWarningReader>();
        builder.Services.AddScoped<ScriptedConfiguration>();
        builder.Services.AddScoped<ReplayDecisionInputs>();
        builder.Services.AddScoped<ReplayInteractionStore>();
        builder.Services.AddScoped<ReplayInteractionCompletion>();
    }

    public static void MapReplayControl(this WebApplication app)
    {
        var group = app.MapGroup("/internal/replay").RequireAuthorization(policy =>
            policy.AddAuthenticationSchemes(ReplayAuthenticationHandler.SchemeName).RequireAuthenticatedUser()
                .RequireClaim(ReplayAuthenticationHandler.ReplayScopeClaim,
                    ReplayAuthenticationHandler.ReplayControlScope)
                .RequireClaim(ReplayAuthenticationHandler.ReplayPurposeClaim,
                    ReplayAuthenticationHandler.ReplayControlPurpose));
        group.MapGet("/calendar", async (ReplayDataset dataset, CancellationToken cancellationToken) =>
            (await dataset.ReadAsync(cancellationToken)).Calendar);
        group.MapGet("/{replayId}/days/{day:int}", ReadAsync);
        group.MapPost("/{replayId}/days/{day:int}", StartAsync);
        if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("AgentReports:RecoveryEnabled"))
        {
            group.MapPost("/{replayId}/reports/{drop:int}/recover/{manager}/{kind}", RecoverReportAsync);
            group.MapPost("/{replayId}/reports/{drop:int}/preview/{manager}/{kind}", PreviewReportAsync);
        }
    }

    private static async Task<IResult> RecoverReportAsync(string replayId, int drop, string manager, string kind,
        ScheduledReportRecovery recovery, CancellationToken cancellationToken)
    {
        if (!ValidReportRecoveryRequest(replayId, drop, manager, kind))
        {
            return Results.BadRequest();
        }

        var result = await recovery.RecoverAsync(replayId, drop, manager, kind == "restated", cancellationToken);
        return result is null ? Results.NotFound() : Results.Ok(result);
    }

    private static async Task<IResult> PreviewReportAsync(string replayId, int drop, string manager, string kind,
        ScheduledReportRecovery recovery, CancellationToken cancellationToken)
    {
        if (!ValidReportRecoveryRequest(replayId, drop, manager, kind))
        {
            return Results.BadRequest();
        }

        var result = await recovery.PreviewAsync(replayId, drop, manager, kind == "restated", cancellationToken);
        return result is null ? Results.NotFound() : Results.Ok(result);
    }

    private static bool ValidReportRecoveryRequest(string replayId, int drop, string manager, string kind) =>
        replayId.Length == 64 && replayId.All(char.IsAsciiHexDigitLower) && drop >= 0 &&
        manager.Length is >= 1 and <= 100 && manager.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') &&
        kind is "original" or "restated";

    private static async Task<IResult> ReadAsync(string replayId, int day, ReplayDataset dataset,
        IReplayRunStore store, HttpContext http, IConfiguration configuration, CancellationToken cancellationToken)
    {
        var inputs = await dataset.ReadAsync(cancellationToken);
        if (!Allows(inputs.Calendar, replayId, day))
        {
            return Results.NotFound();
        }

        var status = await store.ReadAsync(replayId, day, cancellationToken);
        return status is null ? Results.NotFound() : Results.Ok(await CompleteDayAsync(inputs, status, http,
            configuration, cancellationToken));
    }

    private static async Task<IResult> StartAsync(string replayId, int day, ReplayDataset dataset,
        RunCoordinator coordinator, IStringLocalizer<ReplayMessages> messages, HttpContext http,
        IConfiguration configuration, CancellationToken cancellationToken)
    {
        var inputs = await dataset.ReadAsync(cancellationToken);
        if (!Allows(inputs.Calendar, replayId, day))
        {
            return Results.NotFound();
        }

        try
        {
            var status = await coordinator.StartAsync(inputs, day, cancellationToken);
            return Results.Ok(await CompleteDayAsync(inputs, status, http, configuration, cancellationToken));
        }
        catch (ReplayPredecessorException)
        {
            return Results.Problem(messages["PredecessorRequired"], statusCode: StatusCodes.Status409Conflict);
        }
        catch (UnauthorizedAccessException)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (InvalidDataException)
        {
            return Results.Problem(messages["InvalidPinnedInput"],
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }
    }

    private static bool Allows(ReplayCalendar calendar, string replayId, int day) =>
        replayId == calendar.ReplayId && day >= 0 && day <= calendar.LastDropDay;

    private static async Task<ReplayStatus> CompleteDayAsync(EvaluationInputs inputs, ReplayStatus status,
        HttpContext context, IConfiguration configuration, CancellationToken token)
    {
        if (!configuration.GetValue<bool>("AgentReports:Enabled") || status.State != "succeeded")
            return status;
        var reports = await context.RequestServices.GetRequiredService<ScheduledReportCompletion>().ApplyAsync(status, token);
        var interactions = await context.RequestServices.GetRequiredService<ReplayInteractionCompletion>().ApplyAsync(inputs, status, token);
        var state = reports.State == "queued" || interactions.State == "queued" ? "queued"
            : reports.State == "incomplete" || interactions.State == "incomplete" ? "incomplete" : "succeeded";
        return interactions with { State = state, Stages = [.. reports.Stages, .. interactions.Stages.Skip(status.Stages.Count)] };
    }
}
