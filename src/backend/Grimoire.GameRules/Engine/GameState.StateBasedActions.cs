using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>The state-based-action framework: lethal damage, zero toughness, zero life, and game end.</summary>
public sealed partial record GameState
{
    private const string StateBasedActionApplied = "state_based_action_applied";

    /// <summary>
    /// Applies state-based actions: creature deaths, attachment detaching before and after player
    /// losses, zero-life losses, game end, and priority normalization. A commander that would die
    /// returns <c>commander_replacement_required</c> with its designation identifier.
    /// </summary>
    internal RulesResult<GameState> CheckStateBasedActions() =>
        DestroyLethalCreatures().Then(destroyed =>
        {
            var (game, preLossAttachmentActions) = destroyed.Game.DetachInvalidAttachments();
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

            return RulesResult.Success(game.AppendEvent(
                "state_based_actions_checked",
                game.ActivePlayerId,
                null,
                null,
                RulesValue.Map(
                [
                    ("applied", RulesValue.List(losingPlayerIds.Select(static id => (RulesValue)id))),
                    ("creature_actions", RulesValue.List(destroyed.Actions)),
                    ("attachment_actions", RulesValue.List(preLossAttachmentActions.Concat(postLossAttachmentActions))),
                ])));
        });

    /// <summary>Moves lethally damaged and zero-toughness creatures to their owners' graveyards.</summary>
    internal RulesResult<GameState> DestroyLethallyDamagedCreatures() =>
        DestroyLethalCreatures().Then(static destroyed => RulesResult.Success(destroyed.Game));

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
    /// one applied action for each; returns the actions as event details. Nothing moves when a
    /// commander would die.
    /// </summary>
    private RulesResult<(GameState Game, ImmutableArray<RulesValue> Actions)> DestroyLethalCreatures()
    {
        if (BattlefieldObjects().FirstOrDefault(card => IsCommander(card) && HasLethalDamage(card)) is { } commander)
        {
            return RulesResult.Failure<(GameState, ImmutableArray<RulesValue>)>(
                RulesErrorCodes.CommanderReplacementRequired,
                commander.CommanderDesignationId);
        }

        var game = this;
        var actions = ImmutableArray.CreateBuilder<RulesMap>();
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

        return RulesResult.Success((game, actions.Select(static action => (RulesValue)action).ToImmutableArray()));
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
    /// battlefield end, blocks of ended attacks or by departed blockers end, and they no longer declare.
    /// </summary>
    private CombatState CombatWithout(string playerId)
    {
        var attackers = SortedKeyed.From(Combat.Attackers.Where(entry =>
            !IsPlayer(entry.Value, playerId) && FindBattlefieldObject(entry.Key) is not null));
        var blockers = SortedKeyed.From(Combat.Blockers.Where(entry =>
            attackers.ContainsKey(entry.Value) && FindBattlefieldObject(entry.Key) is not null));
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
