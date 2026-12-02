using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Engine;

/// <summary>
/// The rules engine facade. Every operation is pure: it reads an immutable game and returns a new
/// one, and a rules outcome is a <see cref="RulesResult{T}"/>, never an exception.
/// </summary>
public static partial class RulesEngine
{
    /// <summary>The steps <see cref="AdvanceUntilChoice"/> may take when the caller names no budget.</summary>
    public const long DefaultStepBudget = 100;

    /// <summary>
    /// Creates a game from immutable snapshots, Commander seats, and a non-empty seed. Libraries are
    /// shuffled under the seed and opening hands drawn. A seed, seat, or bundle string that is not
    /// valid UTF-16 returns <c>invalid_trusted_input</c>.
    /// </summary>
    public static RulesResult<GameState> NewGame(SnapshotBundle bundle, Format format, IEnumerable<Seat> seats, string seed)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(seats);
        ArgumentNullException.ThrowIfNull(seed);
        return GameState.Create(bundle, format, [.. seats], seed);
    }

    /// <summary>The projection of a game for one viewer.</summary>
    public static GameView View(GameState game, Viewer viewer)
    {
        ArgumentNullException.ThrowIfNull(game);
        return game.View(viewer);
    }

    /// <summary>
    /// Applies an action the caller already trusts, such as a bound legal action or a replay step.
    /// Untrusted callers use <see cref="ApplyLegalAction"/>. State-based actions are checked after
    /// every applied action, before the next player receives priority (rule 704.3).
    /// </summary>
    public static RulesResult<GameState> ApplyAction(GameState game, GameAction action)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(action);
        return Dispatch(game, action).Then(static applied => RulesResult.Success(applied.CheckStateBasedActionsBeforePriority()));
    }

    /// <summary>Runs one action's transition; <see cref="ApplyAction"/> then checks state-based actions before priority.</summary>
    private static RulesResult<GameState> Dispatch(GameState game, GameAction action)
    {
        var playerId = action.PlayerId;
        var args = action.Args;
        if (game.Status == GameStatus.Waiting && game.CommanderZoneChoicePending && action.Type != ActionTypes.ChooseCommanderZone)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.CommanderZoneChoicePending);
        }

        // The legend-rule choice follows any command-zone choice (rule 704.5j).
        if (!game.CommanderZoneChoicePending && action.Type != ActionTypes.KeepLegendaryPermanent && game.LegendRuleChoicePending)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.LegendRuleChoicePending);
        }

        return action.Type switch
        {
            ActionTypes.ChooseCommanderZone => game.ChooseCommanderZone(playerId, args),
            ActionTypes.KeepLegendaryPermanent => game.ChooseLegendToKeep(playerId, args),
            ActionTypes.Draw => game.Draw(playerId),
            ActionTypes.CastSpell => game.CastSpell(playerId, args),
            ActionTypes.PlayLand => game.PlayLand(playerId, args),
            ActionTypes.ActivateManaAbility => game.ActivateManaAbility(playerId, args),
            ActionTypes.ActivateAbility => game.ActivateAbility(playerId, args),
            ActionTypes.BeginCombat => game.BeginCombat(),
            ActionTypes.DeclareAttackers => game.DeclareAttackers(playerId, ArgOrEmptyList(args, "attackers")),
            ActionTypes.DeclareBlockers => game.DeclareBlockers(playerId, ArgOrEmptyList(args, "blockers")),
            ActionTypes.AssignCombatDamage => game.AssignCombatDamage(),
            ActionTypes.Mulligan => game.TakeMulligan(playerId),
            ActionTypes.KeepHand => game.KeepOpeningHand(playerId),
            ActionTypes.BottomHand => game.BottomOpeningHandCards(playerId, ArgOrEmptyList(args, "object_ids")),
            ActionTypes.PassPriority => game.PassPriority(playerId, args),
            _ => RulesResult.Failure<GameState>(RulesErrorCodes.UnsupportedAction),
        };
    }

    /// <summary>
    /// Applies a current legal action by its identifier for an untrusted caller, after checking the
    /// viewer, the expected state hash, the action identifier, and the caller arguments, in that order.
    /// </summary>
    public static RulesResult<GameState> ApplyLegalAction(
        GameState game,
        string playerId,
        Viewer viewer,
        string actionId,
        string expectedStateHash,
        IEnumerable<KeyValuePair<string, RulesValue>>? args = null) =>
        BindLegalAction(game, playerId, viewer, actionId, expectedStateHash, args ?? []).Then(action => ApplyAction(game, action));

    /// <summary>
    /// Returns the game unchanged unless the step budget is spent. A finished game stays finished;
    /// a waiting game is already at a choice, because no automation runs between choices.
    /// </summary>
    public static RulesResult<GameState> AdvanceUntilChoice(GameState game, long stepBudget = DefaultStepBudget)
    {
        ArgumentNullException.ThrowIfNull(game);
        return stepBudget <= 0
            ? RulesResult.Failure<GameState>(RulesErrorCodes.StepBudgetExhausted)
            : RulesResult.Success(game);
    }

    /// <summary>
    /// Replays a trace against a snapshot bundle: the digest must match, then each action is applied
    /// through the trusted path. The first failure is returned with its zero-based action index. A
    /// bundle with a string that is not valid UTF-16 returns <c>invalid_trusted_input</c>.
    /// </summary>
    public static RulesResult<GameState> Replay(Replay replay, SnapshotBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(replay);
        ArgumentNullException.ThrowIfNull(bundle);
        if (bundle.TryDigest() is not { } digest)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.InvalidTrustedInput);
        }

        if (!string.Equals(replay.SnapshotDigest, digest, StringComparison.Ordinal))
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.SnapshotDigestMismatch);
        }

        var created = NewGame(bundle, replay.Format, replay.Seats.IsDefault ? [] : replay.Seats, replay.Seed);
        if (!created.IsSuccess)
        {
            return created;
        }

        var game = created.Value;
        var actions = replay.Actions.IsDefault ? [] : replay.Actions;
        for (var index = 0; index < actions.Length; index++)
        {
            var applied = actions[index] is { } action
                ? ApplyAction(game, action)
                : RulesResult.Failure<GameState>(RulesErrorCodes.InvalidTrustedInput);
            if (!applied.IsSuccess)
            {
                return RulesResult.Failure<GameState>(applied.Error with { ActionIndex = index });
            }

            game = applied.Value;
        }

        return RulesResult.Success(game);
    }

    /// <summary>A replay of <paramref name="actions"/> from the creation inputs of <paramref name="game"/>.</summary>
    public static Replay ReplayFromGame(GameState game, IEnumerable<GameAction> actions)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(actions);
        return new Replay
        {
            Format = game.Format,
            Seats = game.Seats,
            Seed = game.Seed,
            SnapshotDigest = game.SnapshotDigest,
            Actions = [.. actions],
        };
    }

    private static RulesValue ArgOrEmptyList(RulesMap args, string key) =>
        args.Entries.TryGetValue(key, out var value) ? value : RulesValue.List([]);
}

/// <summary>The action types the engine dispatches.</summary>
internal static class ActionTypes
{
    public const string Draw = "draw";
    public const string CastSpell = "cast_spell";
    public const string PlayLand = "play_land";
    public const string ActivateManaAbility = "activate_mana_ability";
    public const string ActivateAbility = "activate_ability";
    public const string BeginCombat = "begin_combat";
    public const string DeclareAttackers = "declare_attackers";
    public const string DeclareBlockers = "declare_blockers";
    public const string AssignCombatDamage = "assign_combat_damage";
    public const string Mulligan = "mulligan";
    public const string KeepHand = "keep_hand";
    public const string BottomHand = "bottom_hand";
    public const string PassPriority = "pass_priority";
    public const string ChooseCommanderZone = "choose_commander_zone";
    public const string KeepLegendaryPermanent = "keep_legendary_permanent";
}
