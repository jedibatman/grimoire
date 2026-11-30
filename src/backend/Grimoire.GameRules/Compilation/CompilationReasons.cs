using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Compilation;

/// <summary>The closed set of reasons an Oracle-text compilation is Partial or Failed.</summary>
internal static class CompilationReasons
{
    /// <summary>The card's layout is not one the grammar compiles. Failed.</summary>
    public const string UnsupportedLayout = "unsupported_layout";

    /// <summary>The catalog facts lack what a snapshot needs, such as a type line. Failed.</summary>
    public const string CatalogFactsInsufficient = "catalog_facts_insufficient";

    /// <summary>The text holds a control character or an unbalanced or nested parenthesis or brace. Failed.</summary>
    public const string MalformedText = "malformed_text";

    /// <summary>An ability line no production accepts.</summary>
    public const string UnmappedSpan = "unmapped_span";

    /// <summary>An ability line two or more productions accept; none is chosen.</summary>
    public const string AmbiguousProduction = "ambiguous_production";

    /// <summary>A recognized node whose behavior the engine does not execute yet.</summary>
    public const string NotLowerable = "not_lowerable";

    /// <summary>A card characteristic no characteristic rule models.</summary>
    public const string CharacteristicNotModeled = "characteristic_not_modeled";

    /// <summary>The catalog's keyword list differs from the keywords the keyword nodes name.</summary>
    public const string KeywordFactsMismatch = "keyword_facts_mismatch";

    /// <summary>The lowered capability failed the capability schema.</summary>
    public const string LoweringRejected = "lowering_rejected";

    /// <summary>The tree's rendering differs from the normalized text.</summary>
    public const string RoundTripMismatch = "round_trip_mismatch";

    /// <summary>Every reason in the set.</summary>
    public static ImmutableSortedSet<string> All { get; } = SortedKeyed.SetFrom(
    [
        UnsupportedLayout,
        CatalogFactsInsufficient,
        MalformedText,
        UnmappedSpan,
        AmbiguousProduction,
        NotLowerable,
        CharacteristicNotModeled,
        KeywordFactsMismatch,
        LoweringRejected,
        RoundTripMismatch,
    ]);
}
