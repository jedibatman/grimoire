using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>The state-based-action framework: lethal damage, zero toughness, zero life, and game end.</summary>
public sealed partial record GameState
{
    private const string StateBasedActionApplied = "state_based_action_applied";

    /// <summary>
    /// Applies state-based actions until none applies (rule 704.3): creature deaths, attachment
    /// detaching before and after player losses, zero-life and empty-library losses, game end, and
    /// priority normalization. Each pass applies every action that applies at once and ends with a
    /// <c>state_based_actions_checked</c> event; another pass follows while the last one applied
    /// something and another action applies. A commander that would die stays where it is, because
    /// commander replacement choices are not modeled: the check records a
    /// <c>state_based_action_deferred</c> event with reason <c>commander_replacement_required</c>
    /// for it once, and every other action still applies.
    /// </summary>
    internal GameState CheckStateBasedActions()
    {
        var game = this;
        var deferredCommanderIds = SortedKeyed.EmptySet();
        while (true)
        {
            (game, var applied, deferredCommanderIds) = game.ApplyStateBasedActionsOnce(deferredCommanderIds);
            if (!applied || game.Status != GameStatus.Waiting || !game.StateBasedActionsPending())
            {
                return game;
            }
        }
    }

    /// <summary>
    /// Checks state-based actions before a player receives priority (rule 704.3). Every applied
    /// action ends here, so a recorded empty-library draw, a player at zero life, or lethal damage
    /// marked outside resolution takes effect before anyone can act. The check runs only when one
    /// would apply, so a state with nothing to do is returned unchanged with no extra event. No one
    /// receives priority in a finished game or while setup is open.
    /// </summary>
    internal GameState CheckStateBasedActionsBeforePriority() =>
        Status != GameStatus.Waiting || SetupOpen || !StateBasedActionsPending() ? this : CheckStateBasedActions();

    /// <summary>
    /// True when a state-based check would apply at least one action. A commander that would die is
    /// not counted, because the check leaves it in place.
    /// </summary>
    private bool StateBasedActionsPending() =>
        !Turn.EmptyLibraryDrawPlayerIds.IsEmpty ||
        Players.Values.Any(static player => !player.HasLost && player.Life <= 0) ||
        BattlefieldObjects().Any(card => !IsCommander(card) && HasLethalDamage(card)) ||
        !DetachInvalidAttachments().Actions.IsEmpty;

    /// <summary>
    /// One pass of state-based actions, all applied at once; reports whether any applied, and the
    /// commanders deferred so far in this check.
    /// </summary>
    private (GameState Game, bool Applied, ImmutableSortedSet<string> DeferredCommanderIds) ApplyStateBasedActionsOnce(
        ImmutableSortedSet<string> deferredCommanderIds)
    {
        var destroyed = DestroyLethalCreatures();
        var game = destroyed.Game;
        foreach (var commander in destroyed.Commanders.Where(card => !deferredCommanderIds.Contains(card.Id)))
        {
            game = game.AppendEvent(
                "state_based_action_deferred",
                commander.OwnerId,
                commander.Id,
                Zone.Battlefield,
                RulesValue.Map(
                [
                    ("action", game.CurrentToughness(commander) <= 0 ? "creature_zero_toughness" : "creature_lethal_damage"),
                    ("card_id", commander.CardId),
                    ("commander_designation_id", commander.CommanderDesignationId!),
                    ("reason", DeferredEffectReasons.CommanderReplacementRequired),
                ]));
        }

        (game, var preLossAttachmentActions) = game.DetachInvalidAttachments();
        var emptyLibraryDraws = game.Turn.EmptyLibraryDrawPlayerIds;
        ImmutableArray<string> losingPlayerIds =
        [
            .. game.Players.Values
                .Where(player => !player.HasLost && (player.Life <= 0 || emptyLibraryDraws.Contains(player.Id, StringComparer.Ordinal)))
                .Select(static player => player.Id),
        ];
        game = losingPlayerIds.Aggregate(game, (current, playerId) => current.LosePlayer(
            playerId,
            current.Players[playerId].Life <= 0 ? "player_lost" : "empty_library_draw_loss",
            RulesValue.EmptyMap));
        game = game with { Turn = game.Turn with { EmptyLibraryDrawPlayerIds = [] } };
        (game, var postLossAttachmentActions) = game.DetachInvalidAttachments();
        game = game.FinishIfDecided().NormalizePriorityAfterStateBasedActions();

        var applied = !destroyed.Actions.IsEmpty || !preLossAttachmentActions.IsEmpty || !emptyLibraryDraws.IsEmpty ||
            !losingPlayerIds.IsEmpty || !postLossAttachmentActions.IsEmpty;
        game = game.AppendEvent(
            "state_based_actions_checked",
            game.ActivePlayerId,
            null,
            null,
            RulesValue.Map(
            [
                ("applied", RulesValue.List(losingPlayerIds.Select(static id => (RulesValue)id))),
                ("creature_actions", RulesValue.List(destroyed.Actions)),
                ("attachment_actions", RulesValue.List(preLossAttachmentActions.Concat(postLossAttachmentActions))),
            ]));
        return (game, applied, deferredCommanderIds.Union(destroyed.Commanders.Select(static card => card.Id)));
    }

    /// <summary>Moves lethally damaged and zero-toughness creatures, other than commanders, to their owners' graveyards.</summary>
    internal GameState DestroyLethallyDamagedCreatures() => DestroyLethalCreatures().Game;

    /// <summary>
    /// Marks a player as lost, removes their objects, stack items, and combat assignments, and emits
    /// the loss with <paramref name="lossType"/> and <paramref name="details"/>. A player who already
    /// lost is unchanged.
    /// </summary>
    internal GameState LosePlayer(string playerId, string lossType, RulesMap details)
    {
        if (!Players.TryGetValue(playerId, out var losing) || losing.HasLost)
        {
            return this;
        }

        var players = SortedKeyed.From(Players.Select(entry => KeyValuePair.Create(
            entry.Key,
            string.Equals(entry.Key, playerId, StringComparison.Ordinal)
                ? entry.Value with { HasLost = true, Zones = new PlayerZones() }
                : entry.Value with { Zones = WithoutObjectsOf(entry.Value.Zones, playerId) })));
        var game = this with
        {
            Players = players,
            Stack = [.. Stack.Where(item => !IsPlayer(item.ControllerId, playerId) && !IsPlayer(item.OwnerId, playerId))],
        };
        game = game with { Combat = game.CombatWithout(playerId) };

        return game.AppendEvent(StateBasedActionApplied, playerId, null, null, RulesValue.Map(details.Entries.SetItem("action", lossType)));
    }

    /// <summary>Finishes the game when at most one player has not lost.</summary>
    internal GameState FinishIfDecided() =>
        Players.Values.Count(static player => !player.HasLost) <= 1 ? this with { Status = GameStatus.Finished } : this;

    /// <summary>
    /// Moves lethal creatures to their owners' graveyards, player by player in turn order, and emits
    /// one applied action for each; returns the actions as event details. A commander that would die
    /// stays on the battlefield and is returned instead, because its replacement is not modeled.
    /// </summary>
    private (GameState Game, ImmutableArray<RulesValue> Actions, ImmutableArray<GameObject> Commanders) DestroyLethalCreatures()
    {
        ImmutableArray<GameObject> commanders = [.. BattlefieldObjects().Where(card => IsCommander(card) && HasLethalDamage(card))];
        var game = this;
        var actions = ImmutableArray.CreateBuilder<RulesMap>();
        foreach (var playerId in TurnOrder)
        {
            var player = game.Players[playerId];
            var lethal = player.Zones.Battlefield.Where(card => !IsCommander(card) && game.HasLethalDamage(card)).ToImmutableArray();
            if (lethal.IsEmpty)
            {
                continue;
            }

            actions.AddRange(lethal.Select(card => RulesValue.Map(
            [
                ("type", game.CurrentToughness(card) <= 0 ? "creature_zero_toughness" : "creature_lethal_damage"),
                ("player_id", card.OwnerId),
                ("object_id", card.Id),
                ("card_id", card.CardId),
            ])));
            var lethalIds = SortedKeyed.SetFrom(lethal.Select(static card => card.Id));
            var zones = player.Zones with
            {
                Battlefield = [.. player.Zones.Battlefield.Where(card => !lethalIds.Contains(card.Id))],
                Graveyard = [.. lethal.Select(static card => MoveToZone(card, Zone.Graveyard)).Concat(player.Zones.Graveyard)],
            };
            game = game.WithPlayer(player with { Zones = zones });
        }

        foreach (var action in actions)
        {
            game = game.AppendEvent(
                StateBasedActionApplied,
                Text(action, "player_id"),
                Text(action, "object_id"),
                Zone.Graveyard,
                RulesValue.Map([("action", action.Entries["type"]), ("card_id", action.Entries["card_id"])]));
        }

        return (game, actions.Select(static action => (RulesValue)action).ToImmutableArray(), commanders);
    }

    /// <summary>A creature with toughness 0 or less, or with damage at least its toughness unless it is indestructible.</summary>
    private bool HasLethalDamage(GameObject card)
    {
        if (!card.Characteristics.IsCreature)
        {
            return false;
        }

        var toughness = CurrentToughness(card);
        return toughness <= 0 || (card.Damage >= toughness && !IsIndestructible(card));
    }

    private static bool IsIndestructible(GameObject card) =>
        card.Characteristics.IsIndestructible || card.Characteristics.Effects.OfType<IndestructibleEffect>().Any();

    /// <summary>Removes, from another player's zones, every object the lost player owns or controls.</summary>
    private static PlayerZones WithoutObjectsOf(PlayerZones zones, string playerId)
    {
        ImmutableArray<GameObject> Keep(ImmutableArray<GameObject> objects) =>
            [.. objects.Where(card => !IsPlayer(card.OwnerId, playerId) && !IsPlayer(card.ControllerId, playerId))];

        return zones with
        {
            Library = Keep(zones.Library),
            Hand = Keep(zones.Hand),
            Battlefield = Keep(zones.Battlefield),
            Graveyard = Keep(zones.Graveyard),
            Exile = Keep(zones.Exile),
            Command = Keep(zones.Command),
        };
    }

    /// <summary>
    /// Combat without the lost player: attacks on them and attacks by creatures that left the
    /// battlefield end, blocks of ended attacks end, and they no longer declare. A block whose
    /// blocker left stays recorded, so its attacker remains blocked and deals no combat damage
    /// (rules 506.4 and 509.1h).
    /// </summary>
    private CombatState CombatWithout(string playerId)
    {
        var attackers = SortedKeyed.From(Combat.Attackers.Where(entry =>
            !IsPlayer(entry.Value, playerId) && FindBattlefieldObject(entry.Key) is not null));
        var blockers = SortedKeyed.From(Combat.Blockers.Where(entry => attackers.ContainsKey(entry.Value)));
        return Combat with
        {
            Attackers = attackers,
            AttackOrder = [.. Combat.AttackOrder.Where(attackers.ContainsKey)],
            Blockers = blockers,
            RequiredBlockerPlayerIds = [.. Combat.RequiredBlockerPlayerIds.Where(id => !IsPlayer(id, playerId))],
            DeclaredBlockerPlayerIds = [.. Combat.DeclaredBlockerPlayerIds.Where(id => !IsPlayer(id, playerId))],
        };
    }

    private static bool IsPlayer(string? candidate, string playerId) => string.Equals(candidate, playerId, StringComparison.Ordinal);

    private static string? Text(RulesMap map, string key) => map.Entries.TryGetValue(key, out var value) && value is RulesText text ? text.Value : null;
}
