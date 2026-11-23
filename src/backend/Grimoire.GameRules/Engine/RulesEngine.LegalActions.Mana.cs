using System.Collections.Immutable;

namespace Grimoire.GameRules.Engine;

/// <summary>The land, mana-ability, activated-ability, and cast legal-action families.</summary>
public static partial class RulesEngine
{
    /// <summary>A <c>play_land</c> action for each playable land in hand, by object identifier.</summary>
    internal static ImmutableArray<GameAction> LandActions(GameState game, string playerId) =>
        throw new NotImplementedException();

    /// <summary>An <c>activate_mana_ability</c> action for each activatable mana ability.</summary>
    internal static ImmutableArray<GameAction> ManaAbilityActions(GameState game, string playerId) =>
        throw new NotImplementedException();

    /// <summary>An <c>activate_ability</c> action for each activatable non-mana ability.</summary>
    internal static ImmutableArray<GameAction> ActivatedAbilityActions(GameState game, string playerId) =>
        throw new NotImplementedException();

    /// <summary>A <c>cast_spell</c> action for each castable commander and target, by object identifier.</summary>
    internal static ImmutableArray<GameAction> CommanderCastActions(GameState game, string playerId) =>
        throw new NotImplementedException();

    /// <summary>A <c>cast_spell</c> action for each castable hand card and target, by object identifier.</summary>
    internal static ImmutableArray<GameAction> HandCastActions(GameState game, string playerId) =>
        throw new NotImplementedException();
}
