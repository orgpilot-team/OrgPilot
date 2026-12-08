using System.Collections.Immutable;

namespace OrgPilot.ChartPresentation.Contracts;

/// <summary>Internal product response. The caller must authorize and validate content before construction.</summary>
public sealed record PresentationResponse<TContent>(string SchemaVersion, string ContentType,
    string ContentId, string ContentVersion, string ScopeRef, string SnapshotId, string Status, TContent Content,
    ImmutableArray<ChartSpec> Charts, ImmutableArray<ChartUnavailable> UnavailableCharts);

public sealed record ChartUnavailable(string ChartId, string Code, string MessageFa);
