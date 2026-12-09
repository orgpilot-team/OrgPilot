using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace OrgPilot.ChartPresentation.Contracts;

public sealed record ChartPoint(string CategoryId,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    decimal? Value, ChartLineage Lineage, string? DisplayText = null);

public sealed record ChartSeries(string Id, string LabelFa, int Order, string Unit, ImmutableArray<ChartPoint> Points);

public sealed record ChartTargetSpec(string Id, string LabelFa,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    decimal Value, string Unit, ChartLineage Lineage, string? DisplayText = null);

/// <summary>Derived presentation data, not an authorization grant or a formal Submission field.</summary>
public sealed record ChartSpec(
    string SchemaVersion, string PolicyVersion, string ChartId,
    string SourceKind, string SourceId, string SourceVersion, string ScopeRef, string SnapshotId,
    string Type, string MeasureRef, string TitleFa, string Unit, ChartAxis Axis,
    ImmutableArray<ChartCategory> Categories, ImmutableArray<ChartSeries> Series,
    ChartTargetSpec? TargetLine, string? EmptyStateFa = null);

public sealed record ChartBuildResult(string State, ChartSpec? Chart, string? Code = null);
