using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>Combat: declarations, combat damage, and commander damage.</summary>
public sealed partial record GameState
{
    /// <summary>Begins combat for the active player in the precombat main phase.</summary>
    internal RulesResult<GameState> BeginCombat() => throw new NotImplementedException();

    /// <summary>Opens attacker declarations when the turn reaches the beginning of combat with no combat begun.</summary>
    internal GameState StartCombatDeclarations() => throw new NotImplementedException();

    /// <summary>Declares attackers; <paramref name="attackers"/> is a list of attacker and defending-player maps.</summary>
    internal RulesResult<GameState> DeclareAttackers(string playerId, RulesValue attackers) => throw new NotImplementedException();

    /// <summary>Declares a defending player's blockers; <paramref name="blockers"/> is a list of blocker and attacker maps.</summary>
    internal RulesResult<GameState> DeclareBlockers(string playerId, RulesValue blockers) => throw new NotImplementedException();

    /// <summary>Assigns and applies combat damage, then commander-damage losses and state-based actions.</summary>
    internal RulesResult<GameState> AssignCombatDamage() => throw new NotImplementedException();
}
