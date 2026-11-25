using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;

namespace Grimoire.Server.Features.Playtesting.Internal.Game;

/// <summary>
/// A seat's legal actions as that seat sees them: the engine's inputs, options, and costs, and
/// the name of the object an action is about when the seat's own projection shows that object.
/// </summary>
internal static class PlaytestActionViews
{
    private const string ObjectIdArg = "object_id";

    /// <summary>The legal actions of <paramref name="playerId"/>, named from <paramref name="seatView"/>.</summary>
    public static ImmutableArray<PlaytestActionView> Of(ImmutableArray<GameAction> actions, GameView seatView)
    {
        ArgumentNullException.ThrowIfNull(seatView);
        return [.. actions.Select(action => Of(action, seatView))];
    }

    /// <summary>One legal action, named from <paramref name="seatView"/>.</summary>
    public static PlaytestActionView Of(GameAction action, GameView seatView)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(seatView);
        return new PlaytestActionView(
            action.Id,
            action.PlayerId,
            action.Type,
            action.Args,
            action.InputKeys,
            action.Inputs,
            action.Costs,
            ObjectName(action, seatView));
    }

    /// <summary>
    /// The name of the action's <c>object_id</c> object, looked up only in the zones the seat's
    /// projection shows; null when the action names no object or the seat cannot see it.
    /// </summary>
    private static string? ObjectName(GameAction action, GameView seatView) =>
        action.Args.Entries.TryGetValue(ObjectIdArg, out var value) && value is RulesText objectId
            ? VisibleObjects(seatView).FirstOrDefault(candidate => string.Equals(candidate.Id, objectId.Value, StringComparison.Ordinal)) is { } found
                ? found.Name ?? found.Characteristics.Capability?.Name ?? found.CardId
                : null
            : null;

    /// <summary>Every object the projection shows: hands it reveals, the public zones, and stack cards.</summary>
    private static IEnumerable<GameObject> VisibleObjects(GameView view)
    {
        foreach (var player in view.Players.Values)
        {
            var zones = player.Zones;
            var hand = zones.Hand is { IsDefault: false } shown ? shown : [];
            foreach (var card in hand.Concat(zones.Battlefield.Select(static permanent => permanent.Card)).Concat(zones.Graveyard).Concat(zones.Exile).Concat(zones.Command))
            {
                yield return card;
            }
        }

        foreach (var item in view.Stack)
        {
            if (item.Card is { } card)
            {
                yield return card;
            }
        }
    }
}
