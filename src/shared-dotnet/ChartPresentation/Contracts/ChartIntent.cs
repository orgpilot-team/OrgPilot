namespace OrgPilot.ChartPresentation.Contracts;

/// <summary>An untrusted request for a chart; never an authority for chart values or access.</summary>
public sealed record ChartIntent(string Type, string MeasureRef, DateOnly? From = null,
    DateOnly? Through = null, string? Grouping = null, bool IncludeComparison = false,
    bool IncludeTarget = false);
