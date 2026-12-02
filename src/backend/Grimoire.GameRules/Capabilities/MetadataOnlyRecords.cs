using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Capabilities;

/// <summary>
/// The closed list of record kinds a production may lower to although the engine keeps them without
/// behavior, each honest only while the engine already treats every player as the record states.
/// The no-maximum-hand-size record is honest because the engine discards nothing in a cleanup step;
/// the change that adds hand-size discard makes it behavioral and removes it from this list.
/// </summary>
internal static class MetadataOnlyRecords
{
    /// <summary>The controller has no maximum hand size: <see cref="NoMaximumHandSizeEffect"/>, whose canonical type this is.</summary>
    public const string NoMaximumHandSize = "no_maximum_hand_size";

    /// <summary>Every metadata-only record kind.</summary>
    public static ImmutableSortedSet<string> All { get; } = SortedKeyed.SetFrom(ImmutableArray.Create(NoMaximumHandSize));

    /// <summary>The list entry an effect record is, or null when it is not metadata-only.</summary>
    public static string? KindOf(CapabilityEffect effect) => effect switch
    {
        NoMaximumHandSizeEffect => NoMaximumHandSize,
        _ => null,
    };

    /// <summary>Whether the effect record is on the metadata-only list.</summary>
    public static bool Contains(CapabilityEffect effect) => KindOf(effect) is not null;
}
