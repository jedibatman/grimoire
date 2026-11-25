using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;

namespace Grimoire.Server.Features.Playtesting.Internal.Game;

/// <summary>
/// The deterministic opponent policy. It scores every legal action in the seat's viewer-scoped
/// context, takes the highest score, and breaks ties by <c>SeededRank.Compute(seed, playerId,
/// actionId)</c>. Inputs come only from what the context publishes: the seat's own hand and the
/// actions' options. A choice among options ties on <c>SeededRank.Compute(seed, playerId,
/// optionId)</c>. Combat reads the seat's view: attacks avoid any blocker that would kill the
/// attacker and survive, and blocks prefer trades the blocker survives, chump-blocking only to
/// survive lethal damage or lethal commander damage.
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
    private const string AssignCombatDamage = "assign_combat_damage";
    private const string ChooseCommanderZone = "choose_commander_zone";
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
    private const long LethalCommanderDamage = 21;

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
            ChooseCommanderZone => ScoreCommanderZone(action),
            DeclareAttackers => ScoreAttacks(context, action),
            DeclareBlockers => ScoreBlocks(context, action),
            AssignCombatDamage => (450L, "assign_combat_damage", RulesValue.EmptyMap),
            PassPriority => ScorePass(context, action),
            _ => (-1L, "unknown_action_type", RulesValue.EmptyMap),
        };
        return new PlaytestAiDecision(context.PlayerId, action.Id, reason, score, input);
    }

    /// <summary>A dead commander goes back to the command zone, where it can be cast again for its tax.</summary>
    private static (long, string, RulesMap) ScoreCommanderZone(PlaytestActionView action) =>
        action.Args.Entries.TryGetValue("destination", out var value) && value is RulesText destination
            ? destination.Value switch
            {
                "command" => (995L, "return_commander_to_command_zone", RulesValue.EmptyMap),
                "graveyard" => (985L, "leave_commander_in_graveyard", RulesValue.EmptyMap),
                _ => (-1L, "unknown_action_type", RulesValue.EmptyMap),
            }
            : (-1L, "unknown_action_type", RulesValue.EmptyMap);

    /// <summary>
    /// Attacks the defender with the lowest life (ties by rank) with every attacker of power above
    /// 0 that no untapped creature of that defender could block, kill, and survive.
    /// </summary>
    private static (long, string, RulesMap) ScoreAttacks(PlaytestAiDecisionContext context, PlaytestActionView action)
    {
        var input = InputOf(action, AttackersInput);
        var rows = Rows(input, "attacker_id", "defending_player_id");
        var creatures = CombatCreatures(context.Table);
        var defender = rows
            .Select(static row => row.Second)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(id => context.Table.Players.TryGetValue(id, out var player) ? player.Life : long.MaxValue)
            .ThenBy(id => Rank(context, id), StringComparer.Ordinal)
            .FirstOrDefault();
        var chosen = rows
            .Where(row => string.Equals(row.Second, defender, StringComparison.Ordinal) &&
                creatures.TryGetValue(row.First, out var attacker) &&
                attacker.Power > 0 &&
                !creatures.Values.Any(blocker =>
                    string.Equals(blocker.ControllerId, defender, StringComparison.Ordinal) &&
                    !blocker.Tapped &&
                    CanBlock(blocker, attacker) &&
                    Kills(blocker, attacker) &&
                    Survives(blocker, attacker)))
            .Select(static row => row.Option.Value)
            .ToImmutableArray();
        return (450L, chosen.IsEmpty ? "decline_attacks" : "declare_attacks", OneEntry(AttackersInput, RulesValue.List(chosen)));
    }

    /// <summary>
    /// Blocks from the published rows only: first the cheapest blocker that kills an attacker and
    /// survives, then the cheapest that survives, then, while the unblocked attackers would deal
    /// lethal damage or lethal commander damage, chump blocks until the seat is safe.
    /// </summary>
    private static (long, string, RulesMap) ScoreBlocks(PlaytestAiDecisionContext context, PlaytestActionView action)
    {
        var input = InputOf(action, BlockersInput);
        var rows = Rows(input, "blocker_id", "attacker_id")
            .Where(row => context.Table.Combat.Attackers.ContainsKey(row.Second))
            .ToImmutableArray();
        var creatures = CombatCreatures(context.Table);
        var attackers = context.Table.Combat.Attackers
            .Where(entry => string.Equals(entry.Value, context.PlayerId, StringComparison.Ordinal) && creatures.ContainsKey(entry.Key))
            .Select(entry => creatures[entry.Key])
            .OrderByDescending(static attacker => attacker.Power)
            .ThenBy(attacker => Rank(context, attacker.Id), StringComparer.Ordinal)
            .ToImmutableArray();
        var usedBlockers = new HashSet<string>(StringComparer.Ordinal);
        var blocked = new HashSet<string>(StringComparer.Ordinal);
        var chosen = new HashSet<string>(StringComparer.Ordinal);

        bool Block(CombatCreature attacker, Func<CombatCreature, bool> fits)
        {
            var row = rows
                .Where(row => string.Equals(row.Second, attacker.Id, StringComparison.Ordinal) &&
                    !usedBlockers.Contains(row.First) &&
                    creatures.TryGetValue(row.First, out var blocker) &&
                    fits(blocker))
                .OrderBy(row => creatures[row.First].Power)
                .ThenBy(row => creatures[row.First].Toughness)
                .ThenBy(row => Rank(context, row.First), StringComparer.Ordinal)
                .Select(static row => (Row?)row)
                .FirstOrDefault();
            if (row is not { } found)
            {
                return false;
            }

            usedBlockers.Add(found.First);
            blocked.Add(attacker.Id);
            chosen.Add(found.Option.Id);
            return true;
        }

        foreach (var attacker in attackers)
        {
            _ = Block(attacker, blocker => Kills(blocker, attacker) && Survives(blocker, attacker));
        }

        foreach (var attacker in attackers.Where(attacker => !blocked.Contains(attacker.Id)))
        {
            _ = Block(attacker, blocker => Survives(blocker, attacker));
        }

        var life = context.Table.Players.TryGetValue(context.PlayerId, out var seat) ? seat.Life : 0;
        bool CommanderLethal(CombatCreature attacker) =>
            attacker.CommanderDesignationId is { } designation &&
            CommanderDamageTaken(context, designation) + Math.Max(0, attacker.Power) >= LethalCommanderDamage;
        bool Threatened() =>
            attackers.Where(attacker => !blocked.Contains(attacker.Id)).Sum(static attacker => Math.Max(0, attacker.Power)) >= life ||
            attackers.Any(attacker => !blocked.Contains(attacker.Id) && CommanderLethal(attacker));

        while (Threatened())
        {
            var blockedOne = attackers
                .Where(attacker => !blocked.Contains(attacker.Id))
                .OrderBy(attacker => CommanderLethal(attacker) ? 0 : 1)
                .ThenByDescending(static attacker => attacker.Power)
                .ThenBy(attacker => Rank(context, attacker.Id), StringComparer.Ordinal)
                .Any(attacker => Block(attacker, static _ => true));
            if (!blockedOne)
            {
                break;
            }
        }

        ImmutableArray<RulesValue> values = input is null || input.Options.IsDefaultOrEmpty
            ? []
            : [.. input.Options.Where(option => chosen.Contains(option.Id)).Select(static option => option.Value)];
        return (450L, values.IsEmpty ? "decline_blocks" : "declare_blocks", OneEntry(BlockersInput, RulesValue.List(values)));
    }

    /// <summary>The commander damage the seat has taken from the commander with this designation.</summary>
    private static long CommanderDamageTaken(PlaytestAiDecisionContext context, string designationId) =>
        context.Table.Commander.Damage.TryGetValue(context.PlayerId, out var byCommander) &&
        byCommander.TryGetValue(designationId, out var damage)
            ? damage
            : 0;

    /// <summary>A declaration row: its option and the two object or player identifiers it pairs.</summary>
    private readonly record struct Row(ActionInputOption Option, string First, string Second);

    /// <summary>The input's options whose values carry both keys, in option order.</summary>
    private static ImmutableArray<Row> Rows(ActionInput? input, string firstKey, string secondKey) =>
        input is null || input.Options.IsDefaultOrEmpty
            ? []
            :
            [
                .. input.Options
                    .Where(static option => option.Value is RulesMap)
                    .Select(option => (Option: option, Map: (RulesMap)option.Value))
                    .Where(entry => entry.Map.Entries.TryGetValue(firstKey, out var first) && first is RulesText &&
                        entry.Map.Entries.TryGetValue(secondKey, out var second) && second is RulesText)
                    .Select(entry => new Row(
                        entry.Option,
                        ((RulesText)entry.Map.Entries[firstKey]).Value,
                        ((RulesText)entry.Map.Entries[secondKey]).Value)),
            ];

    /// <summary>The combat facts of a creature on the battlefield, as the seat's view shows it.</summary>
    private sealed record CombatCreature(
        string Id,
        string ControllerId,
        long Power,
        long Toughness,
        long Damage,
        bool Tapped,
        bool Flying,
        bool Reach,
        bool Indestructible,
        string? CommanderDesignationId);

    /// <summary>Every creature on the battlefield, by object identifier; a missing power or toughness counts as 0.</summary>
    private static ImmutableDictionary<string, CombatCreature> CombatCreatures(GameView table) =>
        table.Players.Values
            .SelectMany(static player => player.Zones.Battlefield)
            .Where(static permanent => permanent.Card.Characteristics.IsCreature)
            .Select(static permanent => new CombatCreature(
                permanent.Card.Id,
                permanent.Card.ControllerId,
                permanent.Power ?? 0,
                permanent.Toughness ?? 0,
                permanent.Card.Damage,
                permanent.Card.Tapped,
                permanent.Keywords.Contains("flying", StringComparer.Ordinal),
                permanent.Keywords.Contains("reach", StringComparer.Ordinal),
                permanent.Card.Characteristics.IsIndestructible || permanent.Card.Characteristics.Effects.OfType<IndestructibleEffect>().Any(),
                permanent.Card.CommanderDesignationId))
            .ToImmutableDictionary(static creature => creature.Id, StringComparer.Ordinal);

    /// <summary>A blocker can block a flying attacker only with flying or reach.</summary>
    private static bool CanBlock(CombatCreature blocker, CombatCreature attacker) =>
        !attacker.Flying || blocker.Flying || blocker.Reach;

    /// <summary>The source's combat damage destroys the target.</summary>
    private static bool Kills(CombatCreature source, CombatCreature target) =>
        !target.Indestructible && source.Power >= target.Toughness - target.Damage;

    /// <summary>The creature survives the other's combat damage.</summary>
    private static bool Survives(CombatCreature creature, CombatCreature other) =>
        creature.Indestructible || creature.Toughness - creature.Damage > other.Power;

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
