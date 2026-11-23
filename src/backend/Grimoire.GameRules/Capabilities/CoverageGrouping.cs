using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Capabilities;

/// <summary>An unsupported card in a coverage report, with the requirements that block it.</summary>
public sealed record CoverageCard
{
    public required string OracleCardId { get; init; }

    public string? Name { get; init; }

    public SupportStatus SupportStatus { get; init; }

    public string? TypeLine { get; init; }

    public ImmutableArray<string> CardTypes { get; init; } = [];

    public ImmutableArray<string> Subtypes { get; init; } = [];

    public ImmutableArray<string> Reasons { get; init; } = [];

    public ImmutableArray<CapabilityRequirement> Requirements { get; init; } = [];
}

/// <summary>The unsupported cards that share one requirement code, with their counts.</summary>
public sealed record CoverageGroup
{
    public required string Code { get; init; }

    public required string Category { get; init; }

    public required string Confidence { get; init; }

    public long Count { get; init; }

    public ImmutableSortedDictionary<string, long> CardTypeCounts { get; init; } = SortedKeyed.Empty<long>();

    public ImmutableSortedDictionary<string, long> SupportStatusCounts { get; init; } = SortedKeyed.Empty<long>();

    public ImmutableArray<CoverageCard> Cards { get; init; } = [];
}

/// <summary>Groups unsupported cards by requirement code, counts them, and orders the groups.</summary>
public static class CoverageGrouping
{
    /// <summary>The requirement groups of a deck's unsupported cards, ordered by category and code.</summary>
    public static ImmutableArray<CoverageGroup> Group(IEnumerable<CoverageCard> unsupportedCards) =>
        throw new NotImplementedException();
}
