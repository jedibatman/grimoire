using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>The state-based-action framework: lethal damage, zero toughness, zero life, and game end.</summary>
public sealed partial record GameState
{

    /// <summary>
    /// Applies state-based actions until none applies (rule 704.3): creature deaths, attachment
    /// detaching before and after player losses, zero-life and empty-library losses, game end, and
    /// priority normalization. Each pass applies every action that applies at once and ends with a
    /// <c>state_based_actions_checked</c> event; another pass follows while the last one applied
    /// something and another action applies. A commander that dies goes to its owner's graveyard
    /// like any creature and leaves its owner a pending command-zone choice (rule 903.9a).
    /// </summary>
    internal GameState CheckStateBasedActions()
    {
        var game = this;
        while (true)
        {
            (game, var applied) = game.ApplyStateBasedActionsOnce();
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

    /// <summary>True when a state-based check would apply at least one action.</summary>
    private bool StateBasedActionsPending() =>
        !Turn.EmptyLibraryDrawPlayerIds.IsEmpty ||
        Players.Values.Any(static player => !player.HasLost && player.Life <= 0) ||
        BattlefieldObjects().Any(HasLethalDamage) ||
        !DetachInvalidAttachments().Actions.IsEmpty;

    /// <summary>One pass of state-based actions, all applied at once; reports whether any applied.</summary>
    private (GameState Game, bool Applied) ApplyStateBasedActionsOnce()
    {
        var destroyed = DestroyLethalCreatures();
        var game = destroyed.Game;
        (game, var preLossAttachmentActions) = game.DetachInvalidAttachments();
        var emptyLibraryDraws = game.Turn.EmptyLibraryDrawPlayerIds;
        ImmutableArray<string> losingPlayerIds =
        [
            .. game.Players.Values
                .Where(player => !player.HasLost && (player.Life <= 0 || emptyLibraryDraws.Contains(player.Id, StringComparer.Ordinal)))
                .Select(static player => player.Id),
        ];
        game = losingPlayerIds.Aggregate(game, (current, playerId) =>
        {
            // A zero-life loss carries the recorded cause of the last life loss; an empty-library loss has none.
            var losing = current.Players[playerId];
            return losing.Life <= 0
                ? current.LosePlayer(playerId, "player_lost", RulesValue.EmptyMap, EventCause.StateBased(losing.LifeLossCause))
                : current.LosePlayer(playerId, "empty_library_draw_loss", RulesValue.EmptyMap, EventCause.StateBased(null));
        });
        game = game with { Turn = game.Turn with { EmptyLibraryDrawPlayerIds = [] } };
        (game, var postLossAttachmentActions) = game.DetachInvalidAttachments();
        game = game.FinishIfDecided().NormalizePriorityAfterStateBasedActions();

        var applied = !destroyed.Actions.IsEmpty || !preLossAttachmentActions.IsEmpty || !emptyLibraryDraws.IsEmpty ||
            !losingPlayerIds.IsEmpty || !postLossAttachmentActions.IsEmpty;
        game = game.AppendEvent(
            GameEventTypes.StateBasedActionsChecked,
            game.ActivePlayerId,
            null,
            null,
            RulesValue.Map(
            [
                ("applied", RulesValue.List(losingPlayerIds.Select(static id => (RulesValue)id))),
                ("creature_actions", RulesValue.List(destroyed.Actions)),
                ("attachment_actions", RulesValue.List(preLossAttachmentActions.Concat(postLossAttachmentActions))),
            ]),
            EventCause.StateBased(null));
        return (game, applied);
    }

    /// <summary>Moves lethally damaged and zero-toughness creatures to their owners' graveyards, recording any commander choice.</summary>
    internal GameState DestroyLethallyDamagedCreatures() => DestroyLethalCreatures().Game;

    /// <summary>
    /// Marks a player as lost, removes their objects, stack items, and combat assignments, and emits
    /// the loss with <paramref name="lossType"/>, <paramref name="details"/>, and <paramref name="cause"/>.
    /// A player who already lost is unchanged.
    /// </summary>
    internal GameState LosePlayer(string playerId, string lossType, RulesMap details, EventCause cause)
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
            Commander = Commander with { ZoneChoices = [.. Commander.ZoneChoices.Where(choice => !IsPlayer(choice.OwnerId, playerId))] },
        };
        game = game with { Combat = game.CombatWithout(playerId) };

        return game.AppendEvent(GameEventTypes.StateBasedActionApplied, playerId, null, null, RulesValue.Map(details.Entries.SetItem("action", lossType)), cause);
    }

    /// <summary>Finishes the game when at most one player has not lost; a finished game holds no command-zone choice.</summary>
    internal GameState FinishIfDecided() =>
        Players.Values.Count(static player => !player.HasLost) <= 1
            ? this with { Status = GameStatus.Finished, Commander = Commander with { ZoneChoices = [] } }
            : this;

    /// <summary>
    /// Moves lethal creatures to their owners' graveyards, player by player in turn order, and emits
    /// one applied action for each; returns the actions as event details. Each commander among them
    /// also leaves its owner a pending command-zone choice, in the order the creatures moved.
    /// </summary>
    private (GameState Game, ImmutableArray<RulesValue> Actions) DestroyLethalCreatures()
    {
        var game = this;
        var choices = ImmutableArray.CreateBuilder<CommanderZoneChoice>();
        var actions = ImmutableArray.CreateBuilder<RulesMap>();
        var causes = ImmutableArray.CreateBuilder<EventCause>();
        var dead = ImmutableArray.CreateBuilder<(GameObject Card, ZoneChangeReason Reason)>();
        foreach (var playerId in TurnOrder)
        {
            var player = game.Players[playerId];
            var lethal = player.Zones.Battlefield.Where(game.HasLethalDamage).ToImmutableArray();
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

            // A lethal-damage death carries the recorded cause of the object's last damage; a
            // zero-toughness death has none. The record is read before the move clears it.
            causes.AddRange(lethal.Select(card => EventCause.StateBased(game.CurrentToughness(card) <= 0 ? null : card.DamageCause)));
            dead.AddRange(lethal.Select(card =>
                (card, game.CurrentToughness(card) <= 0 ? ZoneChangeReason.ZeroToughness : ZoneChangeReason.LethalDamage)));
            choices.AddRange(lethal.Where(IsCommander).Select(static card => new CommanderZoneChoice
            {
                ObjectId = card.Id,
                OwnerId = card.OwnerId,
                CommanderDesignationId = card.CommanderDesignationId!,
            }));
            var lethalIds = SortedKeyed.SetFrom(lethal.Select(static card => card.Id));
            var zones = player.Zones with
            {
                Battlefield = [.. player.Zones.Battlefield.Where(card => !lethalIds.Contains(card.Id))],
                Graveyard = [.. lethal.Select(static card => MoveToZone(card, Zone.Graveyard)).Concat(player.Zones.Graveyard)],
            };
            game = game.WithPlayer(player with { Zones = zones });
        }

        // Every death's zone change precedes the applied actions, with the same cause.
        foreach (var ((card, reason), cause) in dead.Zip(causes))
        {
            game = game.RecordZoneChange(card, Zone.Graveyard, reason, cause);
        }

        foreach (var (action, cause) in actions.Zip(causes))
        {
            game = game.AppendEvent(
                GameEventTypes.StateBasedActionApplied,
                Text(action, "player_id"),
                Text(action, "object_id"),
                Zone.Graveyard,
                RulesValue.Map([("action", action.Entries["type"]), ("card_id", action.Entries["card_id"])]),
                cause);
        }

        if (choices.Count > 0)
        {
            game = game with { Commander = game.Commander with { ZoneChoices = game.Commander.ZoneChoices.AddRange(choices) } };
        }

        return (game, actions.Select(static action => (RulesValue)action).ToImmutableArray());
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
