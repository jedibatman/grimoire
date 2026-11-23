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

    /// <summary>More than one provider claimed the card.</summary>
    public const string CapabilityProviderConflict = "capability_provider_conflict";

    /// <summary>A provider returned a capability for a different card.</summary>
    public const string CapabilityProviderIdentityMismatch = "capability_provider_identity_mismatch";

    /// <summary>The catalog facts have no type line.</summary>
    public const string MissingTypeLine = "missing_type_line";

    /// <summary>A basic land whose produced mana is not known.</summary>
    public const string BasicLandManaUnknown = "basic_land_mana_unknown";

    /// <summary>Every reason in the set.</summary>
    public static ImmutableSortedSet<string> All { get; } = SortedKeyed.SetFrom(
    [
        CapabilityNotAuthored,
        InvalidCapabilitySchema,
        CapabilityProviderConflict,
        CapabilityProviderIdentityMismatch,
        MissingTypeLine,
        BasicLandManaUnknown,
    ]);
}
