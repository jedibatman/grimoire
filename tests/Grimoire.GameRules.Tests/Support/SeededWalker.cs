using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Tests.Support;

/// <summary>One logged walker step: the actor, the action and caller arguments, and the state hash after it.</summary>
internal sealed record WalkStep(
    long Index,
    string PlayerId,
    string ActionId,
    ImmutableArray<KeyValuePair<string, RulesValue>> Args,
    string ExpectedStateHash);

/// <summary>A walk's end state, its log, and the failure that stopped it, if one did.</summary>
internal sealed record WalkResult(GameState Final, ImmutableArray<WalkStep> Log, RulesError? Failure);

/// <summary>
/// Plays a game by seeded choices through the untrusted boundary and logs every step, so a walk can
/// be replayed and compared. The acting seat is the priority player when that seat has legal
/// actions, otherwise the first seat in turn order with any. The chosen action has the lowest
/// <c>SeededRank.Compute(walkSeed, "walk", step, actionId)</c>; each input with published options
/// gets the option with the lowest <c>SeededRank.Compute(walkSeed, "walk", step, actionId,
/// inputKey, optionId)</c>. Inputs that need several options at once are filled when the families
/// that publish them land.
/// </summary>
internal sealed class SeededWalker(string walkSeed)
{
    /// <summary>The step limit of a property walk.</summary>
    public const int PropertyStepLimit = 400;

    public string WalkSeed { get; } = walkSeed;

    /// <summary>Walks until <paramref name="stepLimit"/> steps, until no seat can act, or until an action fails.</summary>
    public WalkResult Walk(GameState start, int stepLimit = PropertyStepLimit)
    {
        var game = start;
        var log = ImmutableArray.CreateBuilder<WalkStep>();
        for (var step = 0L; step < stepLimit; step++)
        {
            if (ActingSeat(game) is not { } seat)
            {
                break;
            }

            var action = ChooseAction(step, seat.Actions);
            var args = ChooseInputs(step, action);
            var result = RulesEngine.ApplyLegalAction(game, seat.PlayerId, Viewer.Seat(seat.PlayerId), action.Id, game.StateHash, args);
            if (!result.IsSuccess)
            {
                return new WalkResult(game, log.ToImmutable(), result.Error);
            }

            game = result.Value;
            log.Add(new WalkStep(step, seat.PlayerId, action.Id, args, game.StateHash));
        }

        return new WalkResult(game, log.ToImmutable(), null);
    }

    /// <summary>The seat that acts next and its legal actions; null when no seat has any.</summary>
    public static (string PlayerId, ImmutableArray<GameAction> Actions)? ActingSeat(GameState game)
    {
        var candidates = game.PriorityPlayerId is { } priority
            ? game.TurnOrder.Where(playerId => !string.Equals(playerId, priority, StringComparison.Ordinal)).Prepend(priority)
            : game.TurnOrder;
        foreach (var playerId in candidates)
        {
            var actions = RulesEngine.LegalActions(game, playerId, Viewer.Seat(playerId));
            if (!actions.IsEmpty)
            {
                return (playerId, actions);
            }
        }

        return null;
    }

    /// <summary>The action with the lowest seeded rank for this step.</summary>
    public GameAction ChooseAction(long step, ImmutableArray<GameAction> actions) =>
        actions.MinBy(action => SeededRank.Compute(WalkSeed, "walk", step, action.Id), StringComparer.Ordinal)
        ?? throw new ArgumentException("A walker step needs at least one action.", nameof(actions));

    /// <summary>One argument per input with options: the option with the lowest seeded rank.</summary>
    public ImmutableArray<KeyValuePair<string, RulesValue>> ChooseInputs(long step, GameAction action) =>
    [
        .. action.Inputs
            .Where(static input => !input.Options.IsDefaultOrEmpty)
            .Select(input => KeyValuePair.Create(
                input.Key,
                input.Options
                    .MinBy(option => SeededRank.Compute(WalkSeed, "walk", step, action.Id, input.Key, option.Id), StringComparer.Ordinal)!
                    .Value)),
    ];
}
