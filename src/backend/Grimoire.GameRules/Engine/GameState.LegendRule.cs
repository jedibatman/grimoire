using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>
/// The legend rule (rule 704.5j): a player who controls two or more legendary permanents with the
/// same name chooses one to keep, and the rest go to their owners' graveyards. The choice follows
/// the other state-based actions and any pending command-zone choice. Nothing is stored: the
/// pending choice is derived from the battlefield.
/// </summary>
public sealed partial record GameState
{
    private const string LegendarySupertype = "Legendary";
    private const string LegendRuleAction = "legend_rule";

    /// <summary>True while a legend group waits for its controller to choose the permanent to keep.</summary>
    internal bool LegendRuleChoicePending => Status == GameStatus.Waiting && !SetupOpen && NextLegendGroup() is not null;

    /// <summary>
    /// The group to settle next: battlefield legendary permanents with the same controller and the
    /// same name, two or more of them, taken in APNAP order of the controller and then by name. Its
    /// members are in object-id order. Null when there is none.
    /// </summary>
    internal ImmutableArray<GameObject>? NextLegendGroup()
    {
        var order = ApnapOrder();
        var group = BattlefieldObjects()
            .Where(static card => card.Characteristics.Supertypes.Contains(LegendarySupertype, StringComparer.Ordinal) && LegendName(card) is not null)
            .GroupBy(static card => (card.ControllerId, Name: LegendName(card)!))
            .Where(static members => members.Skip(1).Any())
            .OrderBy(members => order.IndexOf(members.Key.ControllerId, StringComparer.Ordinal) is var seat and >= 0 ? seat : int.MaxValue)
            .ThenBy(static members => members.Key.ControllerId, StringComparer.Ordinal)
            .ThenBy(static members => members.Key.Name, StringComparer.Ordinal)
            .FirstOrDefault();
        return group is null ? null : StableSort.ByOrdinal(group, static card => card.Id);
    }

    /// <summary>
    /// Keeps the named member of the next legend group and puts every other member on top of its
    /// owner's graveyard. This is not destruction, so indestructible does not save a copy. A
    /// commander put there leaves its owner a pending command-zone choice (rule 903.9a).
    /// </summary>
    internal RulesResult<GameState> ChooseLegendToKeep(string playerId, RulesMap args)
    {
        if (Status != GameStatus.Waiting)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.GameNotActive);
        }

        if (args.Entries.Count != 1 || !args.Entries.TryGetValue("object_id", out var id) || id is not RulesText { Value: var objectId })
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.UnexpectedActionArgs);
        }

        if (SetupOpen ||
            NextLegendGroup() is not { } group ||
            !group.Any(card => string.Equals(card.Id, objectId, StringComparison.Ordinal)) ||
            !string.Equals(group[0].ControllerId, playerId, StringComparison.Ordinal))
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.LegendRuleChoiceNotPending);
        }

        var removed = group.Where(card => !string.Equals(card.Id, objectId, StringComparison.Ordinal)).ToImmutableArray();
        var removedIds = SortedKeyed.SetFrom(removed.Select(static card => card.Id));
        var game = this;
        foreach (var player in Players.Values)
        {
            var buried = removed.Where(card => string.Equals(card.OwnerId, player.Id, StringComparison.Ordinal)).Select(static card => MoveToZone(card, Zone.Graveyard));
            var current = game.Players[player.Id];
            game = game.WithPlayer(current with
            {
                Zones = current.Zones with
                {
                    Battlefield = [.. current.Zones.Battlefield.Where(card => !removedIds.Contains(card.Id))],
                    Graveyard = [.. buried.Concat(current.Zones.Graveyard)],
                },
            });
        }

        var cause = EventCause.StateBased(null);
        game = removed.Aggregate(game, (current, card) => current.RecordZoneChange(card, Zone.Graveyard, ZoneChangeReason.LegendRule, cause));
        game = removed.Aggregate(game, (current, card) => current.AppendEvent(
            GameEventTypes.StateBasedActionApplied,
            card.OwnerId,
            card.Id,
            Zone.Graveyard,
            RulesValue.Map([("action", LegendRuleAction), ("card_id", card.CardId)]),
            cause));

        ImmutableArray<CommanderZoneChoice> choices =
        [
            .. removed.Where(IsCommander).Select(static card => new CommanderZoneChoice
            {
                ObjectId = card.Id,
                OwnerId = card.OwnerId,
                CommanderDesignationId = card.CommanderDesignationId!,
            }),
        ];
        return RulesResult.Success(choices.IsEmpty
            ? game
            : game with { Commander = game.Commander with { ZoneChoices = game.Commander.ZoneChoices.AddRange(choices) } });
    }

    /// <summary>The name the legend rule compares: the object's name, or else its capability's name.</summary>
    private static string? LegendName(GameObject card) => card.Name ?? card.Characteristics.Capability?.Name;
}

/// <summary>The legend-rule choice legal-action family.</summary>
public static partial class RulesEngine
{
    /// <summary>
    /// One keep action per member of the next legend group, in object-id order, when the group's
    /// controller is the player; otherwise none.
    /// </summary>
    internal static ImmutableArray<GameAction> LegendRuleActions(GameState game, string playerId)
    {
        if (game.NextLegendGroup() is not { } group || !string.Equals(group[0].ControllerId, playerId, StringComparison.Ordinal))
        {
            return [];
        }

        return
        [
            .. group.Select(card => new GameAction
            {
                Id = string.Concat(ActionTypes.KeepLegendaryPermanent, ":", card.Id),
                PlayerId = playerId,
                Type = ActionTypes.KeepLegendaryPermanent,
                Args = GameState.OneEntryMap("object_id", card.Id),
            }),
        ];
    }
}
