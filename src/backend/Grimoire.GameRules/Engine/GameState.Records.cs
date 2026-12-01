using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>
/// The helpers every zone change, damage, and life change goes through, so each one leaves an event
/// of its family: <c>object_zone_changed</c>; <c>damage_dealt</c>; and <c>life_lost</c>,
/// <c>life_gained</c>, or <c>life_paid</c>.
/// </summary>
public sealed partial record GameState
{
    /// <summary>
    /// Records a card object's move to <paramref name="to"/>. The event names the owner as its player
    /// and the object as it was before the move, with its controller then.
    /// </summary>
    private GameState RecordZoneChange(GameObject before, Zone to, ZoneChangeReason reason, EventCause cause) =>
        AppendEvent(
            GameEventTypes.ObjectZoneChanged,
            before.OwnerId,
            before.Id,
            to,
            RulesValue.Map(
            [
                ("from_zone", CanonicalNames.Of(before.Zone)),
                ("to_zone", CanonicalNames.Of(to)),
                ("card_id", before.CardId),
                ("owner_id", before.OwnerId),
                ("controller_id", before.ControllerId),
                ("reason", CanonicalNames.Of(reason)),
            ]),
            cause);

    /// <summary>
    /// Marks damage on a battlefield object and, when the amount is positive, records its cause and
    /// emits <c>damage_dealt</c>, which is combat damage when a combat cause deals it.
    /// </summary>
    private GameState DamageObject(string objectId, long amount, EventCause cause)
    {
        if (FindBattlefieldObject(objectId) is not { } card)
        {
            return this;
        }

        var game = UpdateBattlefieldObject(card.ControllerId, objectId, damaged => damaged with
        {
            Damage = damaged.Damage + amount,
            DamageCause = amount > 0 ? cause : damaged.DamageCause,
        });
        return amount <= 0
            ? game
            : game.AppendEvent(
                GameEventTypes.DamageDealt,
                card.ControllerId,
                objectId,
                Zone.Battlefield,
                RulesValue.Map(
                [
                    ("amount", amount),
                    ("target_type", "object"),
                    ("combat", cause.Kind == EventCauseKind.Combat),
                    ("card_id", card.CardId),
                    ("controller_id", card.ControllerId),
                ]),
                cause);
    }

    /// <summary>
    /// Deals damage to a player who has not lost: <c>damage_dealt</c>, then the life loss. A zero
    /// amount deals nothing.
    /// </summary>
    private GameState DealDamageToPlayer(string playerId, long amount, EventCause cause)
    {
        if (amount <= 0 || !Players.TryGetValue(playerId, out var player) || player.HasLost)
        {
            return this;
        }

        return AppendEvent(
                GameEventTypes.DamageDealt,
                playerId,
                null,
                null,
                RulesValue.Map([("amount", amount), ("target_type", "player"), ("combat", cause.Kind == EventCauseKind.Combat)]),
                cause)
            .ChangeLife(playerId, -amount, cause);
    }

    /// <summary>
    /// Changes the life total of a player who has not lost by <paramref name="delta"/>: a loss emits
    /// <c>life_lost</c> and records its cause, a gain emits <c>life_gained</c>, and zero changes nothing.
    /// </summary>
    private GameState ChangeLife(string playerId, long delta, EventCause cause)
    {
        if (delta == 0 || !Players.TryGetValue(playerId, out var player) || player.HasLost)
        {
            return this;
        }

        if (delta < 0)
        {
            return WithPlayer(player with { Life = player.Life + delta, LifeLossCause = cause })
                .AppendEvent(GameEventTypes.LifeLost, playerId, null, null, OneEntryMap("amount", -delta), cause);
        }

        return WithPlayer(player with { Life = player.Life + delta })
            .AppendEvent(GameEventTypes.LifeGained, playerId, null, null, OneEntryMap("amount", delta), cause);
    }

    /// <summary>Pays a positive life cost the caller has checked: lowers the total, records the cause, and emits <c>life_paid</c>.</summary>
    private GameState PayLife(string playerId, long amount, EventCause cause, string? objectId, Zone? zone, RulesMap details)
    {
        var player = Players[playerId];
        return WithPlayer(player with { Life = player.Life - amount, LifeLossCause = cause })
            .AppendEvent(GameEventTypes.LifePaid, playerId, objectId, zone, details, cause);
    }
}
