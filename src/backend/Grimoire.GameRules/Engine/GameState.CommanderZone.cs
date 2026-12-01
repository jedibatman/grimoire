using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>
/// The command-zone choice after a commander dies to a state-based action (rule 903.9a): its owner
/// returns it to the command zone or leaves it in the graveyard before anyone else acts.
/// </summary>
public sealed partial record GameState
{
    internal const string CommandDestination = "command";
    internal const string GraveyardDestination = "graveyard";

    /// <summary>True while a dead commander's owner has yet to choose its zone.</summary>
    internal bool CommanderZoneChoicePending => !Commander.ZoneChoices.IsEmpty;

    /// <summary>
    /// The choice to make next: the first pending entry whose owner comes first in APNAP order, then
    /// in the order the commanders died. Null when none is pending.
    /// </summary>
    internal CommanderZoneChoice? NextCommanderZoneChoice()
    {
        if (!CommanderZoneChoicePending)
        {
            return null;
        }

        var order = ApnapOrder();
        return Commander.ZoneChoices
            .Select(static (choice, index) => (Choice: choice, Index: index))
            .OrderBy(entry => order.IndexOf(entry.Choice.OwnerId, StringComparer.Ordinal) is var seat and >= 0 ? seat : int.MaxValue)
            .ThenBy(static entry => entry.Index)
            .First()
            .Choice;
    }

    /// <summary>
    /// Applies the owner's choice for the next pending commander: <c>command</c> moves it from the
    /// graveyard to its owner's command zone with no damage, untapped, and not summoning sick;
    /// <c>graveyard</c> leaves it. Either way the entry is removed and the choice is recorded.
    /// </summary>
    internal RulesResult<GameState> ChooseCommanderZone(string playerId, RulesMap args)
    {
        if (Status != GameStatus.Waiting)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.GameNotActive);
        }

        var objectId = args.Entries.TryGetValue("object_id", out var id) && id is RulesText idText ? idText.Value : null;
        var next = NextCommanderZoneChoice();
        if (next is null ||
            !string.Equals(next.ObjectId, objectId, StringComparison.Ordinal) ||
            !string.Equals(next.OwnerId, playerId, StringComparison.Ordinal) ||
            OwnerGraveyardHolding(next) is not { } holder)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.CommanderZoneChoiceNotPending);
        }

        var destination = args.Entries.TryGetValue("destination", out var value) && value is RulesText text ? text.Value : null;
        if (destination is not (CommandDestination or GraveyardDestination))
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.UnexpectedActionArgs);
        }

        var card = holder.Zones.Graveyard.First(candidate => string.Equals(candidate.Id, next.ObjectId, StringComparison.Ordinal));
        var game = this with { Commander = Commander with { ZoneChoices = Commander.ZoneChoices.Remove(next) } };
        if (destination == CommandDestination)
        {
            game = game.WithPlayer(holder with
            {
                Zones = holder.Zones with { Graveyard = [.. holder.Zones.Graveyard.Where(candidate => !ReferenceEquals(candidate, card))] },
            });
            var owner = game.Players[next.OwnerId];
            var returned = MoveToZone(card, Zone.Command) with
            {
                ControllerId = owner.Id,
                Damage = 0,
                Tapped = false,
                SummoningSick = false,
            };
            game = game.WithPlayer(owner with { Zones = owner.Zones with { Command = owner.Zones.Command.Add(returned) } })
                .RecordZoneChange(card, Zone.Command, ZoneChangeReason.ReturnedToCommandZone, EventCause.PlayerAction(playerId, card));
        }

        return RulesResult.Success(game.AppendEvent(
            GameEventTypes.CommanderZoneChosen,
            playerId,
            card.Id,
            destination == CommandDestination ? Zone.Command : Zone.Graveyard,
            RulesValue.Map(
            [
                ("card_id", card.CardId),
                ("commander_designation_id", next.CommanderDesignationId),
                ("destination", destination),
            ]),
            EventCause.PlayerAction(playerId, card)));
    }

    /// <summary>The owner, when the choice's commander is still in that owner's graveyard; otherwise null.</summary>
    private PlayerState? OwnerGraveyardHolding(CommanderZoneChoice choice) =>
        Players.TryGetValue(choice.OwnerId, out var owner) &&
        owner.Zones.Graveyard.Any(card => string.Equals(card.Id, choice.ObjectId, StringComparison.Ordinal))
            ? owner
            : null;
}

/// <summary>The command-zone choice legal-action family.</summary>
public static partial class RulesEngine
{
    /// <summary>
    /// The two actions of the next pending command-zone choice when it belongs to the player, the
    /// return first; otherwise none.
    /// </summary>
    internal static ImmutableArray<GameAction> CommanderZoneActions(GameState game, string playerId)
    {
        if (game.NextCommanderZoneChoice() is not { } next || !string.Equals(next.OwnerId, playerId, StringComparison.Ordinal))
        {
            return [];
        }

        GameAction Choice(string destination) => new()
        {
            Id = string.Concat(ActionTypes.ChooseCommanderZone, ":", next.ObjectId, ":", destination),
            PlayerId = playerId,
            Type = ActionTypes.ChooseCommanderZone,
            Args = RulesValue.Map([("destination", destination), ("object_id", next.ObjectId)]),
        };

        return [Choice(GameState.CommandDestination), Choice(GameState.GraveyardDestination)];
    }
}
