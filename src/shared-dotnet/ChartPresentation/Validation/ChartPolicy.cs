namespace OrgPilot.ChartPresentation.Validation;

/// <summary>Immutable effective policy. Hosts must pin the version and effective bounds together.</summary>
public sealed record ChartPolicy(string Version = "chart-policy-v1", int MaxCharts = 10,
    int MaxSeries = 8, int MaxPointsPerSeries = 365, int MaxPointsPerChart = 2000,
    int MaxCategories = 365, int MaxLabelLength = 256, int MaxChartResponseBytes = 2 * 1024 * 1024,
    int MaxLineageReferences = 2000)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Version) || Version.Length > 100 ||
            MaxCharts <= 0 || MaxSeries <= 0 || MaxPointsPerSeries <= 0 ||
            MaxPointsPerChart <= 0 || MaxCategories <= 0 || MaxLabelLength <= 0 ||
            MaxChartResponseBytes <= 0 || MaxLineageReferences <= 0)
            throw new ArgumentOutOfRangeException(nameof(ChartPolicy), "Effective chart policy must have a version and positive bounds.");
    }
}
