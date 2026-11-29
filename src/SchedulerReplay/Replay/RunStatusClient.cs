using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.SchedulerReplay;

internal sealed class RunStatusClient(HttpClient client, ReplayControlSignature signature, TimeProvider time)
{
    public async Task<ReplayCalendar> ReadCalendarAsync(CancellationToken cancellationToken) =>
        await SendAsync<ReplayCalendar>(HttpMethod.Get, "/internal/replay/calendar", cancellationToken)
        ?? throw new InvalidDataException("The Backend API has no replay calendar.");

    public Task<ReplayStatus?> ReadDayAsync(ReplayCalendar calendar, int day, CancellationToken cancellationToken) =>
        SendAsync<ReplayStatus>(HttpMethod.Get, DayPath(calendar, day), cancellationToken);

    public async Task<ReplayStatus> StartDayAsync(ReplayCalendar calendar, int day,
        CancellationToken cancellationToken) =>
        await SendAsync<ReplayStatus>(HttpMethod.Post, DayPath(calendar, day), cancellationToken)
        ?? throw new InvalidDataException("The Backend API did not return an accepted run.");

    private async Task<T?> SendAsync<T>(HttpMethod method, string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add(ReplayControlSignature.Header, signature.Sign(method.Method, path, time.GetUtcNow()));
        using var response = await client.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return default;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"Replay control returned HTTP {(int)response.StatusCode} ({response.StatusCode}).",
                null, response.StatusCode);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
    }

    private static string DayPath(ReplayCalendar calendar, int day) =>
        $"/internal/replay/{Uri.EscapeDataString(calendar.ReplayId)}/days/{day.ToString(CultureInfo.InvariantCulture)}";
}
