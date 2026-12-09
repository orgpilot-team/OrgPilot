using System.Collections.Immutable;

namespace OrgPilot.ChartPresentation.Contracts;

public sealed record ChartSource(string Kind, string Id, string Version, string ScopeRef, string SnapshotId);

/// <summary>The caller supplies these references from already authorized, pinned evidence.</summary>
public sealed record ChartLineage(string QueryId, string EvidenceRef, string ScopeRef, string SnapshotId,
    string SourceVersion, string MeasureRef);

public sealed record ChartCategory(string Id, string LabelFa, int Order);

public sealed record ChartAxis(string Unit, int? DisplayPrecision = null);

public sealed record ChartPointInput(string CategoryId, decimal? Value, ChartLineage Lineage,
    string? DisplayText = null);

public sealed record ChartSeriesInput(string Id, string LabelFa, int Order, string Unit,
    ImmutableArray<ChartPointInput> Points);

public sealed record ChartTarget(string Id, string LabelFa, decimal Value, string Unit, ChartLineage Lineage,
    string? DisplayText = null);

/// <summary>Semantic shape established by the trusted evidence adapter, never by model text.</summary>
public enum ChartResultShape
{
    TimeSeries,
    CategoryComparison,
    AlignedComparison,
    AdditiveComponents,
    PartsOfWhole
}

public sealed record ChartEvidence(string ChartId, ChartSource Source, string MeasureRef, string TitleFa,
    ChartAxis Axis, ChartResultShape Shape, ImmutableArray<ChartCategory> Categories,
    ImmutableArray<ChartSeriesInput> Series, ChartTarget? Target = null,
    DateOnly? From = null, DateOnly? Through = null, string? Grouping = null, bool IncludesComparison = false);
