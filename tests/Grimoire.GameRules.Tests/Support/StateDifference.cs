using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Tests.Support;

/// <summary>
/// Checks that the events of one transition cover its net state difference: every card object
/// whose public zone changed, every increase in marked damage, and every life change. It compares
/// net effect, because one transition can move an object twice; an object's zone-change events
/// must also chain, each starting where the one before ended. Its only exemptions are the three
/// the requirement states: moves between a library and a hand, placement at game creation (never a
/// transition here), and objects that left the game because their owner lost.
/// </summary>
/// <remarks>
/// Net comparison has blind spots the behavior tests cover instead: an extra event that records a
/// real move correctly, an extra event for an object that left the game with its owner, the reason
/// a move records, damage marked on a creature that leaves the battlefield in the same transition,
/// and <c>damage_dealt</c> to a player beyond its life change.
/// </remarks>
internal static class StateDifference
{
    private static readonly ImmutableHashSet<Zone> PublicZones = [Zone.Battlefield, Zone.Graveyard, Zone.Exile, Zone.Stack, Zone.Command];

    /// <summary>Fails naming every part of the difference from <paramref name="before"/> to <paramref name="after"/> no event covers.</summary>
    public static void AssertCovered(GameState before, GameState after, string context = "")
    {
        var gaps = Gaps(before, after);
        Assert.True(gaps.IsEmpty, $"{context} uncovered state difference: {string.Join("; ", gaps)}");
    }

    /// <summary>Every part of the difference no event of the transition covers, described.</summary>
    public static ImmutableArray<string> Gaps(GameState before, GameState after)
    {
        var events = after.Events.Skip(before.Events.Count).ToImmutableArray();
        var gaps = ImmutableArray.CreateBuilder<string>();
        AddZoneGaps(before, after, events, gaps);
        AddDamageGaps(before, after, events, gaps);
        AddLifeGaps(before, after, events, gaps);
        return gaps.ToImmutable();
    }

    private static void AddZoneGaps(GameState before, GameState after, ImmutableArray<GameEvent> events, ImmutableArray<string>.Builder gaps)
    {
        var was = Locate(before);
        var now = Locate(after);
        foreach (var objectId in was.Keys.Union(now.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var from = was.TryGetValue(objectId, out var old) ? old.Zone : (Zone?)null;
            var to = now.TryGetValue(objectId, out var current) ? current.Zone : (Zone?)null;
            var recorded = events
                .Where(gameEvent => gameEvent.Type == GameEventTypes.ObjectZoneChanged && gameEvent.ObjectId == objectId)
                .ToImmutableArray();
            for (var index = 1; index < recorded.Length; index++)
            {
                if (Text(recorded[index], "from_zone") != Text(recorded[index - 1], "to_zone"))
                {
                    gaps.Add($"{objectId}'s zone changes do not chain: {Text(recorded[index - 1], "to_zone")} then {Text(recorded[index], "from_zone")}");
                }
            }

            if (from == to || !(IsPublic(from) || IsPublic(to)))
            {
                if (!recorded.IsEmpty && (Text(recorded[0], "from_zone") != Name(from) || Text(recorded[^1], "to_zone") != Name(to)))
                {
                    gaps.Add($"{objectId} went {Name(from)} to {Name(to)} but its events record {Text(recorded[0], "from_zone")} to {Text(recorded[^1], "to_zone")}");
                }

                continue;
            }

            // An object that left the game because its owner lost has no destination zone.
            if (to is null && (!after.Players.TryGetValue(old.OwnerId, out var owner) || owner.HasLost))
            {
                continue;
            }

            var moves = recorded;
            if (moves.IsEmpty)
            {
                gaps.Add($"{objectId} moved {Name(from)} to {Name(to)} with no {GameEventTypes.ObjectZoneChanged}");
            }
            else if (Text(moves[0], "from_zone") != Name(from) || Text(moves[^1], "to_zone") != Name(to))
            {
                gaps.Add($"{objectId} moved {Name(from)} to {Name(to)} but its events record {Text(moves[0], "from_zone")} to {Text(moves[^1], "to_zone")}");
            }
        }
    }

    private static void AddDamageGaps(GameState before, GameState after, ImmutableArray<GameEvent> events, ImmutableArray<string>.Builder gaps)
    {
        var marked = Battlefield(before).ToDictionary(static card => card.Id, static card => card.Damage, StringComparer.Ordinal);
        foreach (var card in Battlefield(after))
        {
            var increase = card.Damage - (marked.TryGetValue(card.Id, out var damage) ? damage : 0);
            var dealt = events
                .Where(gameEvent => gameEvent.Type == GameEventTypes.DamageDealt && gameEvent.ObjectId == card.Id)
                .Sum(static gameEvent => Amount(gameEvent));
            if (increase > 0 && dealt < increase)
            {
                gaps.Add($"{card.Id} gained {increase} marked damage but {GameEventTypes.DamageDealt} records {dealt}");
            }
        }
    }

    private static void AddLifeGaps(GameState before, GameState after, ImmutableArray<GameEvent> events, ImmutableArray<string>.Builder gaps)
    {
        foreach (var (playerId, player) in after.Players)
        {
            var delta = player.Life - before.Players[playerId].Life;
            var recorded = events.Where(gameEvent => gameEvent.PlayerId == playerId).Sum(static gameEvent => gameEvent.Type switch
            {
                GameEventTypes.LifeGained => Amount(gameEvent),
                GameEventTypes.LifeLost or GameEventTypes.LifePaid => -Amount(gameEvent),
                _ => 0,
            });
            if (delta != recorded)
            {
                gaps.Add($"{playerId}'s life changed by {delta} but its life events record {recorded}");
            }
        }
    }

    /// <summary>Every card object's zone and owner: player zones, and spells on the stack. Other stack items are not card objects.</summary>
    private static Dictionary<string, (Zone Zone, string OwnerId)> Locate(GameState game)
    {
        var located = new Dictionary<string, (Zone, string)>(StringComparer.Ordinal);
        foreach (var player in game.Players.Values)
        {
            foreach (var (zone, cards) in new[]
                     {
                         (Zone.Library, player.Zones.Library), (Zone.Hand, player.Zones.Hand), (Zone.Battlefield, player.Zones.Battlefield),
                         (Zone.Graveyard, player.Zones.Graveyard), (Zone.Exile, player.Zones.Exile), (Zone.Command, player.Zones.Command),
                     })
            {
                foreach (var card in cards)
                {
                    located.Add(card.Id, (zone, card.OwnerId));
                }
            }
        }

        foreach (var item in game.Stack.Where(static item => item.Type == StackItemType.Spell))
        {
            if (item.Card is { } card)
            {
                located.Add(card.Id, (Zone.Stack, card.OwnerId));
            }
        }

        return located;
    }

    private static IEnumerable<GameObject> Battlefield(GameState game) =>
        game.Players.Values.SelectMany(static player => player.Zones.Battlefield);

    private static bool IsPublic(Zone? zone) => zone is { } known && PublicZones.Contains(known);

    private static string Name(Zone? zone) => zone is { } known ? CanonicalNames.Of(known) : "nowhere";

    private static string? Text(GameEvent gameEvent, string key) =>
        gameEvent.Details.Entries.TryGetValue(key, out var value) && value is RulesText text ? text.Value : null;

    private static long Amount(GameEvent gameEvent) =>
        gameEvent.Details.Entries.TryGetValue("amount", out var value) && value is RulesInteger amount ? amount.Value : 0;
}
