using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>The setup, draw, and pass-priority legal-action families.</summary>
public static partial class RulesEngine
{
    private const string ObjectIdsInput = "object_ids";

    /// <summary>
    /// The player's opening-hand actions while setup is open: bottoming owed cards, or keeping or
    /// taking a mulligan in declaration order.
    /// </summary>
    internal static ImmutableArray<GameAction> SetupActions(GameState game, string playerId)
    {
        var setup = game.Setup;
        if (setup.WaitingBottomPlayerIds.Contains(playerId, StringComparer.Ordinal))
        {
            return [BottomHandAction(game, playerId)];
        }

        if (!setup.WaitingBottomPlayerIds.IsEmpty ||
            setup.MulliganDeclarations.ContainsKey(playerId) ||
            setup.KeptPlayerIds.Contains(playerId, StringComparer.Ordinal) ||
            !string.Equals(game.SetupDeclarerId(), playerId, StringComparison.Ordinal))
        {
            return [];
        }

        var keep = new GameAction { Id = ActionTypes.KeepHand, PlayerId = playerId, Type = ActionTypes.KeepHand };
        return game.MulliganAllowed(playerId)
            ? [keep, new GameAction { Id = ActionTypes.Mulligan, PlayerId = playerId, Type = ActionTypes.Mulligan }]
            : [keep];
    }

    /// <summary>The draw action when the player's draw-step draw is pending; otherwise none.</summary>
    internal static ImmutableArray<GameAction> DrawActions(GameState game, string playerId) =>
        game.DrawStepPending(playerId) ? [new GameAction { Id = ActionTypes.Draw, PlayerId = playerId, Type = ActionTypes.Draw }] : [];

    /// <summary>The pass-priority action, with any resolution choice the top stack item asks for.</summary>
    internal static GameAction PassPriorityAction(GameState game, string playerId)
    {
        // Only a stack item can ask for a resolution choice.
        var inputs = game.Stack.IsEmpty ? [] : PassPriorityInputs(game, playerId);
        return new GameAction
        {
            Id = ActionTypes.PassPriority,
            PlayerId = playerId,
            Type = ActionTypes.PassPriority,
            InputKeys = [.. inputs.Select(static input => input.Key)],
            Inputs = inputs,
        };
    }

    /// <summary>
    /// Bottoming the owed cards: the engine binds the required count, and the caller chooses exactly
    /// that many hand cards, offered as options by object identifier.
    /// </summary>
    private static GameAction BottomHandAction(GameState game, string playerId)
    {
        var count = GameState.CountFor(game.Setup.BottomCounts, playerId);
        var options = game.Players[playerId].Zones.Hand
            .Select(static card => new ActionInputOption
            {
                Id = card.Id,
                Label = card.Name,
                Value = card.Id,
                Details = GameState.OneEntryMap("card_id", card.CardId),
            });
        return new GameAction
        {
            Id = ActionTypes.BottomHand,
            PlayerId = playerId,
            Type = ActionTypes.BottomHand,
            Args = GameState.OneEntryMap("required_count", count),
            InputKeys = [ObjectIdsInput],
            Inputs =
            [
                new ActionInput
                {
                    Key = ObjectIdsInput,
                    Kind = ObjectIdsInput,
                    Min = count,
                    Max = count,
                    Options = StableSort.ByOrdinal(options, static option => option.Id),
                    Visibility = InputVisibility.Controller,
                },
            ],
        };
    }
}
