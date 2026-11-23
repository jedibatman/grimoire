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
/// <c>SeededRank.Compute(walkSeed, "walk", step, actionId)</c>. Every input with published options
/// is filled from its options ranked by <c>SeededRank.Compute(walkSeed, "walk", step, actionId,
/// inputKey, optionId)</c>: a single-value input gets the lowest-ranked option's value, and a list
/// input gets a list of option values (see <see cref="ChooseInputs"/>).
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

    /// <summary>
    /// One argument per input with published options. A single-value input gets the value of its
    /// lowest-ranked option. A list input takes option values in rank order, skipping an option that
    /// names an object already chosen (a bottomed card, an attacker, a blocker, or a blocked
    /// attacker), up to its maximum: an exact-count input takes the first ones it can, and a subset
    /// input keeps an option only when its rank starts with a hex digit below 8, then tops up in rank
    /// order to its minimum. An input kind the walker does not know throws, so a new family cannot be
    /// filled wrongly by accident.
    /// </summary>
    public ImmutableArray<KeyValuePair<string, RulesValue>> ChooseInputs(long step, GameAction action) =>
    [
        .. action.Inputs
            .Where(static input => !input.Options.IsDefaultOrEmpty)
            .Select(input => KeyValuePair.Create(input.Key, Fill(step, action.Id, input))),
    ];

    private RulesValue Fill(long step, string actionId, ActionInput input)
    {
        var ranked = input.Options
            .Select(option => (Option: option, Rank: SeededRank.Compute(WalkSeed, "walk", step, actionId, input.Key, option.Id)))
            .OrderBy(static ranked => ranked.Rank, StringComparer.Ordinal)
            .ToImmutableArray();
        if (ListObjects(input.Kind) is not { } objectsOf)
        {
            return ranked[0].Option.Value;
        }

        var max = input.Max ?? ranked.Length;
        var min = input.Min ?? 0;
        var exact = min == max;
        var chosen = new List<ActionInputOption>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        bool TryTake(ActionInputOption option)
        {
            var objects = objectsOf(option);
            if (chosen.Count >= max || chosen.Contains(option) || objects.Any(used.Contains))
            {
                return false;
            }

            chosen.Add(option);
            used.UnionWith(objects);
            return true;
        }

        foreach (var (option, rank) in ranked)
        {
            if (exact || rank[0] < '8')
            {
                TryTake(option);
            }
        }

        foreach (var (option, _) in ranked)
        {
            if (chosen.Count >= min)
            {
                break;
            }

            TryTake(option);
        }

        return RulesValue.List(chosen.Select(static option => option.Value));
    }

    /// <summary>
    /// For a list input kind, the objects each option names, which no two chosen options may share;
    /// null for a single-value kind.
    /// </summary>
    private static Func<ActionInputOption, ImmutableArray<string>>? ListObjects(string kind) => kind switch
    {
        "object_ids" => static option => [option.Id],
        "attackers" => static option => [Text(option, "attacker_id")],
        "blockers" => static option => [Text(option, "blocker_id"), Text(option, "attacker_id")],
        "boolean" or "integer" or "library_card" or "mana_color" or "object_id" or "player" => null,
        _ => throw new InvalidOperationException("The walker cannot fill the input kind " + kind + "."),
    };

    private static string Text(ActionInputOption option, string key) =>
        option.Value is RulesMap map && map.Entries.TryGetValue(key, out var value) && value is RulesText text
            ? text.Value
            : throw new InvalidOperationException("Option " + option.Id + " has no text " + key + ".");
}
