using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using static Grimoire.GameRules.Capabilities.Providers.ProviderSupport;

namespace Grimoire.GameRules.Capabilities;

/// <summary>An unsupported card in a coverage report, with the requirements that block it.</summary>
public sealed record CoverageCard
{
    public required string OracleCardId { get; init; }

    public string? Name { get; init; }

    /// <summary>The card's support status; null when it is not known, which counts as <c>unknown</c>.</summary>
    public SupportStatus? SupportStatus { get; init; }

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
    private const string Unknown = "unknown";

    /// <summary>The requirement groups of a deck's unsupported cards, ordered by category and code.</summary>
    public static ImmutableArray<CoverageGroup> Group(IEnumerable<CoverageCard> unsupportedCards)
    {
        ArgumentNullException.ThrowIfNull(unsupportedCards);
        var pairs = unsupportedCards
            .SelectMany(static card => OrEmpty(card.Requirements).Select(requirement => (Requirement: requirement, Card: card with { Requirements = [] })))
            .ToImmutableArray();
        var groups = pairs
            .GroupBy(static pair => pair.Requirement.Code, StringComparer.Ordinal)
            .Select(static group => ToGroup(group.Key, [.. group]));
        return [.. groups.OrderBy(static group => group.Category, StringComparer.Ordinal).ThenBy(static group => group.Code, StringComparer.Ordinal)];
    }

    private static CoverageGroup ToGroup(string code, ImmutableArray<(CapabilityRequirement Requirement, CoverageCard Card)> pairs)
    {
        var cards = pairs
            .Select(static pair => pair.Card)
            .DistinctBy(static card => card.OracleCardId, StringComparer.Ordinal)
            .OrderBy(static card => (card.Name ?? "").ToLowerInvariant(), StringComparer.Ordinal)
            .ThenBy(static card => card.OracleCardId, StringComparer.Ordinal)
            .ToImmutableArray();
        return new CoverageGroup
        {
            Code = code,
            Category = pairs[0].Requirement.Category,
            Confidence = pairs.Select(static pair => pair.Requirement.Confidence).MinBy(ConfidenceRank, StableSort.Integers)!,
            Count = cards.Length,
            CardTypeCounts = Counts(cards.SelectMany(static card => OrEmpty(card.CardTypes) is { IsEmpty: false } types ? types : [Unknown])),
            SupportStatusCounts = Counts(cards.Select(static card => card.SupportStatus is { } status ? CanonicalNames.Of(status) : Unknown)),
            Cards = cards,
        };
    }

    private static int ConfidenceRank(string confidence) => confidence switch
    {
        "high" => 0,
        "medium" => 1,
        "low" => 2,
        _ => 3,
    };

    private static ImmutableSortedDictionary<string, long> Counts(IEnumerable<string> values)
    {
        var counts = SortedKeyed.Builder<long>();
        foreach (var value in values)
        {
            counts[value] = counts.GetValueOrDefault(value) + 1;
        }

        return counts.ToImmutable();
    }
}
