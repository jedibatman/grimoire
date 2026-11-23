using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>Opening hands: mulligan declarations in turn order, free mulligans, and bottoming.</summary>
public sealed partial record GameState
{
    /// <summary>Declares a mulligan for the current declaration round.</summary>
    internal RulesResult<GameState> TakeMulligan(string playerId) => throw new NotImplementedException();

    /// <summary>Keeps the opening hand for the current declaration round.</summary>
    internal RulesResult<GameState> KeepOpeningHand(string playerId) => throw new NotImplementedException();

    /// <summary>
    /// Puts the cards the player owes on the bottom of their library; <paramref name="objectIds"/>
    /// is a list of hand object identifiers.
    /// </summary>
    internal RulesResult<GameState> BottomOpeningHandCards(string playerId, RulesValue objectIds) =>
        throw new NotImplementedException();
}
