using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Capabilities;

/// <summary>The closed set of reasons a snapshot or capability is unsupported.</summary>
public static class CapabilityUnsupportedReasons
{
    /// <summary>No capability has been authored for the card yet.</summary>
    public const string CapabilityNotAuthored = "capability_not_authored";

    /// <summary>A supported capability failed the capability schema and was downgraded.</summary>
    public const string InvalidCapabilitySchema = "invalid_capability_schema";

    /// <summary>The catalog facts have no type line.</summary>
    public const string MissingTypeLine = "missing_type_line";

    /// <summary>A basic land whose produced mana is not known.</summary>
    public const string BasicLandManaUnknown = "basic_land_mana_unknown";

    /// <summary>The card's manifest row agrees with its live compile but records the tier <c>not_supported</c>.</summary>
    public const string CapabilityNotCovered = "capability_not_covered";

    /// <summary>The support manifest has no row for the card's Oracle ID.</summary>
    public const string CapabilityNotAssessed = "capability_not_assessed";

    /// <summary>The card's live compile differs from its manifest row in its faces, outcome, or records.</summary>
    public const string SupportManifestStale = "support_manifest_stale";

    /// <summary>No readable support manifest of the current format, parser version, and grammar digest is held.</summary>
    public const string SupportManifestUnavailable = "support_manifest_unavailable";

    /// <summary>Every reason in the set.</summary>
    public static ImmutableSortedSet<string> All { get; } = SortedKeyed.SetFrom(
    [
        CapabilityNotAuthored,
        InvalidCapabilitySchema,
        MissingTypeLine,
        BasicLandManaUnknown,
        CapabilityNotCovered,
        CapabilityNotAssessed,
        SupportManifestStale,
        SupportManifestUnavailable,
    ]);
}
