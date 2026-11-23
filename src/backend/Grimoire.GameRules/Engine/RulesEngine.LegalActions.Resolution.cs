using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>The combat-declaration and resolution-choice legal-action families.</summary>
public static partial class RulesEngine
{
    private const string AttackersInput = "attackers";
    private const string BlockersInput = "blockers";
    private const string AttackerIdKey = "attacker_id";

    /// <summary>
    /// The player's open combat declaration: declaring attackers, declaring blockers, or assigning
    /// combat damage once every defender has declared. Empty when none is open to the player.
    /// </summary>
    internal static ImmutableArray<GameAction> CombatDeclarationActions(GameState game, string playerId)
    {
        var combat = game.Combat;
        var isActive = string.Equals(game.ActivePlayerId, playerId, StringComparison.Ordinal);
        if (isActive && combat.Phase == CombatPhase.DeclareAttackers)
        {
            return [DeclarationAction(ActionTypes.DeclareAttackers, playerId, AttackersInput, AttackOptions(game, playerId))];
        }

        if (combat.Phase == CombatPhase.DeclareBlockers &&
            combat.RequiredBlockerPlayerIds.Contains(playerId, StringComparer.Ordinal) &&
            !combat.DeclaredBlockerPlayerIds.Contains(playerId, StringComparer.Ordinal))
        {
            // Each blocker blocks one attacker and each attacker takes at most one blocker, so at
            // most the smaller of the two counts can be declared.
            var blocks = BlockOptions(game, playerId);
            var attackersBlockable = blocks
                .Select(static row => row.Item2.Value is RulesMap map && map.Entries[AttackerIdKey] is RulesText attacker ? attacker.Value : string.Empty)
                .Distinct(StringComparer.Ordinal)
                .Count();
            return [DeclarationAction(ActionTypes.DeclareBlockers, playerId, BlockersInput, blocks, attackersBlockable)];
        }

        if (isActive && combat.Phase == CombatPhase.DeclareBlockers && game.AllDefendersDeclared)
        {
            return [new GameAction { Id = ActionTypes.AssignCombatDamage, PlayerId = playerId, Type = ActionTypes.AssignCombatDamage }];
        }

        return [];
    }

    /// <summary>
    /// The choice inputs a pass by <paramref name="playerId"/> carries for the top stack item, such
    /// as a target player or a scry decision; empty when the top item asks for none. Called only
    /// with a non-empty stack; an empty-stack pass offers no inputs without reaching it.
    /// </summary>
    internal static ImmutableArray<ActionInput> PassPriorityInputs(GameState game, string playerId) =>
        game.PassChoiceOf(playerId) switch
        {
            PassChoice.TargetPlayer =>
            [
                new ActionInput
                {
                    Key = "target_player_id",
                    Kind = "player",
                    Visibility = InputVisibility.Controller,
                    Options =
                    [
                        .. game.TargetPlayerChoices().Select(static player => new ActionInputOption
                        {
                            Id = player.Id,
                            Label = player.Id,
                            Value = player.Id,
                            Details = GameState.OneEntryMap("graveyard_count", (long)player.Zones.Graveyard.Length),
                        }),
                    ],
                },
            ],
            PassChoice.Scry => [ScryInput(game.ScryTopCard(playerId)!)],
            _ => [],
        };

    private static ActionInput ScryInput(GameObject top)
    {
        var card = GameState.OneEntryMap(
            "card",
            RulesValue.Map(
            [
                ("id", top.Id),
                ("card_id", top.CardId),
                ("name", top.Name),
                ("type_line", top.Characteristics.TypeLine),
                ("card_types", RulesValue.List(top.Characteristics.CardTypes.Select(static type => (RulesValue)type))),
                ("subtypes", RulesValue.List(top.Characteristics.Subtypes.Select(static type => (RulesValue)type))),
            ]));
        return new ActionInput
        {
            Key = "scry_bottom",
            Kind = "boolean",
            Required = false,
            Visibility = InputVisibility.Controller,
            Options =
            [
                new ActionInputOption { Id = "keep_on_top", Label = "Keep on top", Value = false, Details = card },
                new ActionInputOption { Id = "put_on_bottom", Label = "Put on bottom", Value = true, Details = card },
            ],
        };
    }

    /// <summary>
    /// A declaration action whose optional input takes a list of rows. Each legal row is an option;
    /// the caller picks any subset, at most one row per creature.
    /// </summary>
    private static GameAction DeclarationAction(
        string type,
        string playerId,
        string inputKey,
        ImmutableArray<(string CreatureId, ActionInputOption Option)> rows,
        long maxRows = long.MaxValue) =>
        new()
        {
            Id = type,
            PlayerId = playerId,
            Type = type,
            InputKeys = [inputKey],
            Inputs =
            [
                new ActionInput
                {
                    Key = inputKey,
                    Kind = inputKey,
                    Required = false,
                    Min = 0,
                    Max = Math.Min(rows.Select(static row => row.CreatureId).Distinct(StringComparer.Ordinal).Count(), maxRows),
                    Options = [.. rows.Select(static row => row.Option)],
                    Visibility = InputVisibility.Public,
                },
            ],
        };

    /// <summary>Every legal attacker and defending-player pair, by attacker identifier then turn order.</summary>
    private static ImmutableArray<(string, ActionInputOption)> AttackOptions(GameState game, string playerId)
    {
        var defenders = game.LivingPlayerIds().Where(id => !string.Equals(id, playerId, StringComparison.Ordinal)).ToImmutableArray();
        return
        [
            .. StableSort.ByOrdinal(game.Players[playerId].Zones.Battlefield.Where(card => game.CannotAttackReason(card) is null), static card => card.Id)
                .SelectMany(attacker => defenders.Select(defenderId => (attacker.Id, new ActionInputOption
                {
                    Id = string.Concat(attacker.Id, ":attacks:", defenderId),
                    Label = attacker.Name,
                    Value = RulesValue.Map([("attacker_id", attacker.Id), ("defending_player_id", defenderId)]),
                }))),
        ];
    }

    /// <summary>Every legal blocker and attacker pair, by blocker identifier then attack order.</summary>
    private static ImmutableArray<(string, ActionInputOption)> BlockOptions(GameState game, string playerId) =>
    [
        .. StableSort.ByOrdinal(game.Players[playerId].Zones.Battlefield, static card => card.Id)
            .SelectMany(blocker => game.Combat.AttackOrder
                .Where(attackerId => game.BlockError(playerId, blocker.Id, attackerId) is null)
                .Select(attackerId => (blocker.Id, new ActionInputOption
                {
                    Id = string.Concat(blocker.Id, ":blocks:", attackerId),
                    Label = blocker.Name,
                    Value = RulesValue.Map([("blocker_id", blocker.Id), ("attacker_id", attackerId)]),
                }))),
    ];
}
