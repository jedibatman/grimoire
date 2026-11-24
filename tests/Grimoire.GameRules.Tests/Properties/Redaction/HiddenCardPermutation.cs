using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Properties.Redaction;

/// <summary>
/// Permutes card contents among one player's hidden objects. Identifiers, zones, order, and counts
/// stay; each object's card identifier, name, and characteristics move one place along the zone, so
/// the top card of a library and every option a card's identity decides can change. Objects with a
/// commander designation keep their contents: which card is a commander is public through the
/// commander bookkeeping, not hidden information.
/// </summary>
internal static class HiddenCardPermutation
{
    /// <summary>The permuted game, and whether any object's contents actually changed.</summary>
    public static (GameState Game, bool Changed) Rotate(GameState game, string playerId, Zone zone)
    {
        var player = game.Players[playerId];
        var objects = zone switch
        {
            Zone.Library => player.Zones.Library,
            Zone.Hand => player.Zones.Hand,
            _ => throw new ArgumentOutOfRangeException(nameof(zone), zone, "Only libraries and hands are hidden."),
        };
        var pool = Enumerable.Range(0, objects.Length).Where(index => objects[index].CommanderDesignationId is null).ToArray();
        var permuted = objects.ToBuilder();
        var changed = false;
        for (var k = 0; k < pool.Length; k++)
        {
            var target = objects[pool[k]];
            var source = objects[pool[(k + 1) % pool.Length]];
            var moved = target with { CardId = source.CardId, Name = source.Name, Characteristics = source.Characteristics };
            changed |= !string.Equals(TestGames.Canonical(moved), TestGames.Canonical(target), StringComparison.Ordinal);
            permuted[pool[k]] = moved;
        }

        var zones = zone == Zone.Library
            ? player.Zones with { Library = permuted.ToImmutable() }
            : player.Zones with { Hand = permuted.ToImmutable() };
        return (game.WithPlayer(player with { Zones = zones }), changed);
    }
}
