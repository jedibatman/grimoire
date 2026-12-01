using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Tests.Support;

/// <summary>Assertions on the zone-change, damage, and life events, naming every field so an unexpected one fails.</summary>
internal static class EventAssert
{
    /// <summary>The events of <paramref name="type"/> after the first <paramref name="since"/> events.</summary>
    public static ImmutableArray<GameEvent> Since(GameState game, int since, string type) =>
        [.. game.Events.Skip(since).Where(gameEvent => gameEvent.Type == type)];

    /// <summary>The types of the events after the first <paramref name="since"/> events.</summary>
    public static ImmutableArray<string> TypesSince(GameState game, int since) =>
        [.. game.Events.Skip(since).Select(static gameEvent => gameEvent.Type)];

    /// <summary>The one <c>object_zone_changed</c> event for the object after the first <paramref name="since"/> events.</summary>
    public static GameEvent ZoneChangeOf(GameState game, string objectId, int since = 0) =>
        Assert.Single(Since(game, since, GameEventTypes.ObjectZoneChanged), gameEvent => gameEvent.ObjectId == objectId);

    /// <summary>Asserts an <c>object_zone_changed</c> event's fields; the owner is its player and the destination its zone.</summary>
    public static void ZoneChanged(
        GameEvent gameEvent,
        string objectId,
        string cardId,
        string ownerId,
        string controllerId,
        Zone from,
        Zone to,
        ZoneChangeReason reason)
    {
        Assert.Equal(
            (GameEventTypes.ObjectZoneChanged, ownerId, objectId, (Zone?)to),
            (gameEvent.Type, gameEvent.PlayerId, gameEvent.ObjectId, gameEvent.Zone));
        Assert.Equal(
            RulesValue.Map(
            [
                ("from_zone", CanonicalNames.Of(from)),
                ("to_zone", CanonicalNames.Of(to)),
                ("card_id", cardId),
                ("owner_id", ownerId),
                ("controller_id", controllerId),
                ("reason", CanonicalNames.Of(reason)),
            ]),
            gameEvent.Details);
    }

    /// <summary>Asserts a <c>damage_dealt</c> event on a battlefield object: its controller is the event's player.</summary>
    public static void DamagedObject(GameEvent gameEvent, string objectId, string cardId, string controllerId, long amount, bool combat)
    {
        Assert.Equal(
            (GameEventTypes.DamageDealt, controllerId, objectId, (Zone?)Zone.Battlefield),
            (gameEvent.Type, gameEvent.PlayerId, gameEvent.ObjectId, gameEvent.Zone));
        Assert.Equal(
            RulesValue.Map([("amount", amount), ("target_type", "object"), ("combat", combat), ("card_id", cardId), ("controller_id", controllerId)]),
            gameEvent.Details);
    }

    /// <summary>Asserts a <c>damage_dealt</c> event on a player, which names no object or zone.</summary>
    public static void DamagedPlayer(GameEvent gameEvent, string playerId, long amount, bool combat)
    {
        Assert.Equal(
            (GameEventTypes.DamageDealt, playerId, (string?)null, (Zone?)null),
            (gameEvent.Type, gameEvent.PlayerId, gameEvent.ObjectId, gameEvent.Zone));
        Assert.Equal(RulesValue.Map([("amount", amount), ("target_type", "player"), ("combat", combat)]), gameEvent.Details);
    }

    /// <summary>Asserts a <c>life_lost</c> or <c>life_gained</c> event, which names the player and no object or zone.</summary>
    public static void LifeChanged(GameEvent gameEvent, string type, string playerId, long amount)
    {
        Assert.Equal(
            (type, playerId, (string?)null, (Zone?)null),
            (gameEvent.Type, gameEvent.PlayerId, gameEvent.ObjectId, gameEvent.Zone));
        Assert.Equal(RulesValue.Map([("amount", amount)]), gameEvent.Details);
    }
}
