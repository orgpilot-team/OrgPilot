using System.Collections.Immutable;
using System.Text.Json;
using OrgPilot.ChartPresentation.Contracts;

namespace OrgPilot.ChartPresentation.Serialization;

public static class ChartSpecSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public static byte[] Serialize(ChartSpec chart) => JsonSerializer.SerializeToUtf8Bytes(chart, Options);

    public static byte[] SerializeChartSection(ImmutableArray<ChartSpec> charts,
        ImmutableArray<ChartUnavailable> unavailableCharts) =>
        JsonSerializer.SerializeToUtf8Bytes(new { Charts = charts, UnavailableCharts = unavailableCharts }, Options);

    public static byte[] SerializeBundle(ChartBundle bundle) => JsonSerializer.SerializeToUtf8Bytes(bundle, Options);

    public static ChartBundle DeserializeBundle(string json) =>
        JsonSerializer.Deserialize<ChartBundle>(json, Options) ?? throw new JsonException("Missing chart bundle.");

    public static byte[] Serialize<TContent>(PresentationResponse<TContent> response) =>
        JsonSerializer.SerializeToUtf8Bytes(response, Options);
}
