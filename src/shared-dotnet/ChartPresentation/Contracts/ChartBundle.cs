using System.Collections.Immutable;
using OrgPilot.ChartPresentation.Validation;

namespace OrgPilot.ChartPresentation.Contracts;

/// <summary>Persisted chart section with the exact policy that produced it. No business content or credentials.</summary>
public sealed record ChartBundle(ChartPolicy Policy, ImmutableArray<ChartSpec> Charts,
    ImmutableArray<ChartUnavailable> UnavailableCharts);
