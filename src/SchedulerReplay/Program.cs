using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OrgPilot.Foundation.Observability;
using OrgPilot.Foundation.Replay;
using OrgPilot.SchedulerReplay;

var checkOnly = args is ["--check"];
var replay = args.FirstOrDefault() == "--replay";
var builder = Host.CreateApplicationBuilder(checkOnly || replay ? [] : args);
builder.Services.AddFoundationObservability(builder.Logging, builder.Configuration, "orgpilot-scheduler-replay");
var backendUrl = builder.Configuration["Backend:BaseUrl"];
if (!Uri.TryCreate(backendUrl, UriKind.Absolute, out var backendUri) ||
    backendUri.Scheme is not ("http" or "https"))
{
    throw new InvalidOperationException("Backend:BaseUrl must be an absolute HTTP or HTTPS URL.");
}

var dayBudget = new ReplayDayBudget(builder.Environment.IsDevelopment()
    ? builder.Configuration.GetValue("Replay:DevelopmentDaySeconds", DurableJobPolicy.DaySeconds)
    : DurableJobPolicy.DaySeconds);
builder.Services.AddSingleton(dayBudget);

builder.Services.AddHttpClient("backend", client =>
{
    client.BaseAddress = backendUri;
    client.Timeout = TimeSpan.FromSeconds(5);
});

if (replay)
{
    var key = builder.Configuration["Replay:ControlKey"]
        ?? throw new InvalidOperationException("Replay:ControlKey must be configured.");
    builder.Services.AddSingleton(new ReplayControlSignature(key));
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddHttpClient<RunStatusClient>(client =>
    {
        client.BaseAddress = backendUri;
        client.Timeout = TimeSpan.FromSeconds(30);
    }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
    builder.Services.AddTransient<ReplayCommand>();
}

using var host = builder.Build();
await host.StartAsync();
if (replay)
{
    if (args is not ["--replay", var firstText, var lastText] ||
        !int.TryParse(firstText, NumberStyles.None, CultureInfo.InvariantCulture, out var first) ||
        !int.TryParse(lastText, NumberStyles.None, CultureInfo.InvariantCulture, out var last))
    {
        Console.Error.WriteLine("Use --replay FIRST_DROP LAST_DROP.");
        return 2;
    }

    var command = host.Services.GetRequiredService<ReplayCommand>();
    var stoppingToken = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
    try
    {
        return await command.RunAsync(first, last, stoppingToken);
    }
    catch (HttpRequestException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
    finally
    {
        await host.StopAsync();
    }
}

using (var activity = FoundationObservability.Activities.StartActivity("scheduler.foundation.check"))
{
    using var client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient("backend");
    using var response = await client.GetAsync("/health/ready");
    response.EnsureSuccessStatusCode();
    host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SchedulerStartup")
        .LogInformation("Scheduler foundation ready. Replay day budget is {DaySeconds} seconds.", dayBudget.Seconds);
}

if (checkOnly)
{
    await host.StopAsync();
}
else
{
    await host.WaitForShutdownAsync();
}

return 0;
