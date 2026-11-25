using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;

namespace Grimoire.Server.Features.Playtesting.Internal.Game;

/// <summary>
/// The deterministic opponent policy. It scores every legal action in the seat's viewer-scoped
/// context, takes the highest score, and breaks ties by <c>SeededRank.Compute(seed, playerId,
/// actionId)</c>. Inputs come only from what the context publishes: the seat's own hand and the
/// actions' options. A choice among options ties on <c>SeededRank.Compute(seed, playerId,
/// optionId)</c>.
/// </summary>
internal sealed class OpponentPolicy : IPlaytestOpponentPolicy
{
    // Action types the score table knows.
    private const string KeepHand = "keep_hand";
    private const string BottomHand = "bottom_hand";
    private const string Draw = "draw";
    private const string PlayLand = "play_land";
    private const string ActivateManaAbility = "activate_mana_ability";
    private const string ActivateAbility = "activate_ability";
    private const string CastSpell = "cast_spell";
    private const string DeclareAttackers = "declare_attackers";
    private const string DeclareBlockers = "declare_blockers";
    private const string PassPriority = "pass_priority";

    // Input keys the policy fills.
    private const string ObjectIdsInput = "object_ids";
    private const string RevealCardInput = "reveal_card_id";
    private const string ColorInput = "color";
    private const string TargetObjectInput = "target_object_id";
    private const string TargetPlayerInput = "target_player_id";
    private const string XValueInput = "x_value";
    private const string AttackersInput = "attackers";
    private const string BlockersInput = "blockers";
    private const string LibraryCardInput = "library_card_id";

    private const string CommanderCastPrefix = "cast_commander";

    public RulesResult<PlaytestAiDecision> Choose(PlaytestAiDecisionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrEmpty(context.Seed))
        {
            return RulesResult.Failure<PlaytestAiDecision>(PlaytestRulesErrors.InvalidSeed());
        }

        if (context.LegalActions.IsDefaultOrEmpty)
        {
            return RulesResult.Failure<PlaytestAiDecision>(PlaytestRulesErrors.IllegalActionId());
        }

        var chosen = context.LegalActions
            .Select(action => (Decision: Score(context, action), Rank: Rank(context, action.Id)))
            .OrderByDescending(static scored => scored.Decision.Score)
            .ThenBy(static scored => scored.Rank, StringComparer.Ordinal)
            .First();
        return RulesResult.Success(chosen.Decision);
    }

    /// <summary>The tie-break rank of an action or option identifier for the deciding seat.</summary>
    public static string Rank(PlaytestAiDecisionContext context, string id)
    {
        ArgumentNullException.ThrowIfNull(context);
        return SeededRank.Compute(context.Seed, context.PlayerId, id);
    }

    private static PlaytestAiDecision Score(PlaytestAiDecisionContext context, PlaytestActionView action)
    {
        var (score, reason, input) = action.Type switch
        {
            // A library search is never modeled, even where the engine makes the card choice
            // optional; passing priority stays available whatever the stack asks for.
            not PassPriority when InputOf(action, LibraryCardInput) is not null => Unsupported(),
            KeepHand => (1_000L, "keep_opening_hand", RulesValue.EmptyMap),
            BottomHand => (990L, "bottom_opening_hand", OneEntry(ObjectIdsInput, BottomHandObjects(context, action))),
            Draw => (900L, "draw_required_card", RulesValue.EmptyMap),
            PlayLand => (800L, "play_available_land", RevealLand(action)),
            ActivateManaAbility => ScoreManaAbility(context, action),
            ActivateAbility => ScoreActivatedAbility(context, action),
            CastSpell => ScoreCast(action),
            DeclareAttackers => (450L, "decline_unmodeled_attacks", OneEntry(AttackersInput, RulesValue.List([]))),
            DeclareBlockers => (450L, "decline_unmodeled_blocks", OneEntry(BlockersInput, RulesValue.List([]))),
            PassPriority => ScorePass(context, action),
            _ => (-1L, "unknown_action_type", RulesValue.EmptyMap),
        };
        return new PlaytestAiDecision(context.PlayerId, action.Id, reason, score, input);
    }

    /// <summary>
    /// The owed count of the seat's own visible hand, in ascending rank order. The hand comes
    /// from the seat's projection, never from the action's options.
    /// </summary>
    private static RulesList BottomHandObjects(PlaytestAiDecisionContext context, PlaytestActionView action)
    {
        var count = action.Args.Entries.TryGetValue("required_count", out var value) && value is RulesInteger integer ? integer.Value : 0;
        if (count <= 0 ||
            !context.Table.Players.TryGetValue(context.PlayerId, out var player) ||
            player.Zones.Hand is not { IsDefault: false } hand)
        {
            return RulesValue.List([]);
        }

        return RulesValue.List(hand
            .Select(static card => card.Id)
            .OrderBy(id => Rank(context, id), StringComparer.Ordinal)
            .Take((int)Math.Min(count, int.MaxValue))
            .Select(static id => (RulesValue)id));
    }

    /// <summary>The reveal option with the lowest ordinal identifier; no life payment, so no <c>pay_life</c>.</summary>
    private static RulesMap RevealLand(PlaytestActionView action) =>
        InputOf(action, RevealCardInput) is { } reveal &&
        reveal.Options.OrderBy(static option => option.Id, StringComparer.Ordinal).FirstOrDefault() is { } option
            ? OneEntry(RevealCardInput, option.Value)
            : RulesValue.EmptyMap;

    private static (long, string, RulesMap) ScoreManaAbility(PlaytestAiDecisionContext context, PlaytestActionView action) =>
        RequiredInputKeys(action) switch
        {
            [] => (700L, "develop_mana", RulesValue.EmptyMap),
            [ColorInput] when RankedOption(context, InputOf(action, ColorInput)) is { } color =>
                (700L, "develop_mana", OneEntry(ColorInput, color.Value)),
            _ => Unsupported(),
        };

    private static (long, string, RulesMap) ScoreActivatedAbility(PlaytestAiDecisionContext context, PlaytestActionView action) =>
        RequiredInputKeys(action) switch
        {
            [] => (550L, "activate_supported_ability", RulesValue.EmptyMap),
            [TargetObjectInput] when TargetObject(context, InputOf(action, TargetObjectInput)) is { } target =>
                (550L, "activate_targeted_ability", OneEntry(TargetObjectInput, target.Value)),
            _ => Unsupported(),
        };

    private static (long, string, RulesMap) ScoreCast(PlaytestActionView action)
    {
        var input = RequiredInputKeys(action) switch
        {
            [] => RulesValue.EmptyMap,
            [XValueInput] when LargestX(InputOf(action, XValueInput)) is { } x => OneEntry(XValueInput, x),
            _ => null,
        };
        if (input is null)
        {
            return Unsupported();
        }

        return action.Id.StartsWith(CommanderCastPrefix, StringComparison.Ordinal)
            ? (650L, "cast_commander", input)
            : (600L, "cast_supported_spell", input);
    }

    /// <summary>
    /// Passing priority, with a target player when the top stack item asks for one. An optional
    /// scry choice is left out, so the card stays on top.
    /// </summary>
    private static (long, string, RulesMap) ScorePass(PlaytestAiDecisionContext context, PlaytestActionView action) =>
        TargetPlayer(context, InputOf(action, TargetPlayerInput)) is { } target
            ? (0L, "pass_with_target_player", OneEntry(TargetPlayerInput, target.Value))
            : (0L, "pass_no_useful_action", RulesValue.EmptyMap);

    private static (long, string, RulesMap) Unsupported() => (-2L, "unsupported_required_input", RulesValue.EmptyMap);

    /// <summary>
    /// A target player: opponents before the seat itself; when any candidate has cards in its
    /// graveyard, the fullest graveyard first and then rank; otherwise the first published option.
    /// </summary>
    private static ActionInputOption? TargetPlayer(PlaytestAiDecisionContext context, ActionInput? input)
    {
        if (input is null || input.Options.IsDefaultOrEmpty)
        {
            return null;
        }

        var opponents = input.Options.Where(option => !string.Equals(option.Id, context.PlayerId, StringComparison.Ordinal)).ToImmutableArray();
        var candidates = opponents.IsEmpty ? input.Options : opponents;
        return candidates.Any(static option => GraveyardCount(option) > 0)
            ? candidates
                .OrderByDescending(GraveyardCount)
                .ThenBy(option => Rank(context, option.Id), StringComparer.Ordinal)
                .First()
            : candidates[0];
    }

    /// <summary>A target object: tapped objects first, then rank.</summary>
    private static ActionInputOption? TargetObject(PlaytestAiDecisionContext context, ActionInput? input) =>
        input is null || input.Options.IsDefaultOrEmpty
            ? null
            : input.Options
                .OrderBy(static option => Tapped(option) ? 0 : 1)
                .ThenBy(option => Rank(context, option.Id), StringComparer.Ordinal)
                .First();

    /// <summary>The option with the lowest rank.</summary>
    private static ActionInputOption? RankedOption(PlaytestAiDecisionContext context, ActionInput? input) =>
        input is null || input.Options.IsDefaultOrEmpty
            ? null
            : input.Options.OrderBy(option => Rank(context, option.Id), StringComparer.Ordinal).First();

    /// <summary>The largest non-negative published X value.</summary>
    private static RulesInteger? LargestX(ActionInput? input) =>
        input is null || input.Options.IsDefaultOrEmpty
            ? null
            : input.Options
                .Select(static option => option.Value)
                .OfType<RulesInteger>()
                .Where(static value => value.Value >= 0)
                .MaxBy(static value => value.Value);

    private static ImmutableArray<string> RequiredInputKeys(PlaytestActionView action) =>
        action.Inputs.IsDefaultOrEmpty
            ? []
            : [.. action.Inputs.Where(static input => input.Required).Select(static input => input.Key).Distinct(StringComparer.Ordinal)];

    private static ActionInput? InputOf(PlaytestActionView action, string key) =>
        action.Inputs.IsDefaultOrEmpty
            ? null
            : action.Inputs.FirstOrDefault(input => string.Equals(input.Key, key, StringComparison.Ordinal));

    private static long GraveyardCount(ActionInputOption option) =>
        option.Details.Entries.TryGetValue("graveyard_count", out var value) && value is RulesInteger { Value: >= 0 } count ? count.Value : 0;

    private static bool Tapped(ActionInputOption option) =>
        option.Details.Entries.TryGetValue("tapped", out var value) && value is RulesBoolean { Value: true };

    private static RulesMap OneEntry(string key, RulesValue value) => RulesValue.Map([(key, value)]);
}
