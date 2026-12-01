using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Localization;
using Npgsql;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.RunControl.Resources;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackendApi.Modules.RunControl;

internal static class ReplayEndpoints
{
    public static void AddReplayControl(this WebApplicationBuilder builder, string productConnection, string key)
    {
        builder.Services.AddSingleton(new ReplayControlSignature(key));
        builder.Services.AddSingleton(TimeProvider.System);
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
    }

    private static async Task<IResult> ReadAsync(string replayId, int day, ReplayDataset dataset,
        IReplayRunStore store, CancellationToken cancellationToken)
    {
        var inputs = await dataset.ReadAsync(cancellationToken);
        if (!Allows(inputs.Calendar, replayId, day))
        {
            return Results.NotFound();
        }

        var status = await store.ReadAsync(replayId, day, cancellationToken);
        return status is null ? Results.NotFound() : Results.Ok(status);
    }

    private static async Task<IResult> StartAsync(string replayId, int day, ReplayDataset dataset,
        RunCoordinator coordinator, IStringLocalizer<ReplayMessages> messages, CancellationToken cancellationToken)
    {
        var inputs = await dataset.ReadAsync(cancellationToken);
        if (!Allows(inputs.Calendar, replayId, day))
        {
            return Results.NotFound();
        }

        try
        {
            return Results.Ok(await coordinator.StartAsync(inputs, day, cancellationToken));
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
}
