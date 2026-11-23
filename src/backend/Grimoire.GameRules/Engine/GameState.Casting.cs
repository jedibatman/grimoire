using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>Casting spells from the hand and the command zone.</summary>
public sealed partial record GameState
{
    /// <summary>
    /// Casts the spell <paramref name="args"/> names (<c>object_id</c>, <c>source_zone</c>, and any
    /// targets, X value, or library card), paying its cost from the mana pool.
    /// </summary>
    internal RulesResult<GameState> CastSpell(string playerId, RulesMap args) => throw new NotImplementedException();
}
