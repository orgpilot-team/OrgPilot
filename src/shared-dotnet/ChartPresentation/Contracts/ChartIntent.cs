using System.Text.Json.Serialization;

namespace OrgPilot.ChartPresentation.Contracts;

/// <summary>An untrusted request for a chart; never an authority for chart values or access.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ChartIntent(string Type, string MeasureRef, DateOnly? From = null,
    DateOnly? Through = null, string? Grouping = null, bool IncludeComparison = false,
    bool IncludeTarget = false);
