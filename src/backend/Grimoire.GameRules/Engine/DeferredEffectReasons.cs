using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>The closed set of reasons a capability effect is deferred instead of applied.</summary>
public static class DeferredEffectReasons
{
    public const string CommanderReplacementRequired = "commander_replacement_required";

    public const string InvalidLibraryCard = "invalid_library_card";

    public const string LibraryCardMissing = "library_card_missing";

    public const string LibraryCardNotFound = "library_card_not_found";

    public const string PlayerMissing = "player_missing";

    public const string TargetMissing = "target_missing";

    public const string TargetOrEffectNotModeled = "target_or_effect_not_modeled";

    public const string TargetPlayerMissing = "target_player_missing";

    public const string XValueMissing = "x_value_missing";

    /// <summary>Every reason in the set.</summary>
    public static readonly ImmutableSortedSet<string> All = SortedKeyed.SetFrom(
    [
        CommanderReplacementRequired,
        InvalidLibraryCard,
        LibraryCardMissing,
        LibraryCardNotFound,
        PlayerMissing,
        TargetMissing,
        TargetOrEffectNotModeled,
        TargetPlayerMissing,
        XValueMissing,
    ]);
}
