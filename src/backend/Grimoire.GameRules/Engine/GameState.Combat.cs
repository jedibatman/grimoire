using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>Combat: declarations, combat damage, and commander damage.</summary>
public sealed partial record GameState
{
    private const string AttackerIdKey = "attacker_id";
    private const string BlockerIdKey = "blocker_id";
    private const string DefendingPlayerIdKey = "defending_player_id";
    private const long CommanderDamageLimit = 21;

    /// <summary>Begins combat for the active player in the precombat main phase.</summary>
    internal RulesResult<GameState> BeginCombat()
    {
        if (SetupOpen)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.SetupPhaseOpen);
        }

        if (Status != GameStatus.Waiting)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.GameNotActive);
        }

        return RulesResult.Success((this with
        {
            Turn = Turn with { Phase = TurnPhase.Combat, Step = TurnStep.BeginningOfCombat, DrawStepDrawn = false },
        }).StartCombatDeclarations());
    }

    /// <summary>Opens attacker declarations when the turn reaches the beginning of combat with no combat begun.</summary>
    internal GameState StartCombatDeclarations() =>
        (this with { Combat = new CombatState { Phase = CombatPhase.DeclareAttackers } })
            .AppendEvent(GameEventTypes.CombatBegun, ActivePlayerId, null, null, RulesValue.EmptyMap, EventCause.TurnRule(null, null));

    /// <summary>Declares attackers; <paramref name="attackers"/> is a list of attacker and defending-player maps.</summary>
    internal RulesResult<GameState> DeclareAttackers(string playerId, RulesValue attackers)
    {
        if (Combat.Phase != CombatPhase.DeclareAttackers)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.NotDeclaringAttackers);
        }

        if (!string.Equals(playerId, ActivePlayerId, StringComparison.Ordinal))
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.NotActivePlayer);
        }

        if (ReadPairs(attackers, AttackerIdKey, DefendingPlayerIdKey) is not { } rows)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.UnexpectedActionArgs);
        }

        var attackMap = SortedKeyed.Empty<string>();
        foreach (var (attackerId, defenderId) in rows)
        {
            if (AttackError(playerId, attackerId, defenderId, attackMap) is { } error)
            {
                return RulesResult.Failure<GameState>(error);
            }

            attackMap = attackMap.Add(attackerId, defenderId);
        }

        ImmutableArray<string> attackOrder = [.. rows.Select(static row => row.First)];
        var defenders = SortedKeyed.SetFrom(attackMap.Values);
        var game = attackOrder.Aggregate(
            this,
            (current, attackerId) => current.HasKeyword(current.FindBattlefieldObject(attackerId)!, "vigilance")
                ? current
                : current.UpdateBattlefieldObject(playerId, attackerId, static card => card with { Tapped = true }));
        game = game with
        {
            Combat = new CombatState
            {
                Phase = CombatPhase.DeclareBlockers,
                Attackers = attackMap,
                AttackOrder = attackOrder,
                RequiredBlockerPlayerIds = [.. TurnOrder.Where(defenders.Contains)],
            },
        };
        return RulesResult.Success(game.AppendEvent(GameEventTypes.AttackersDeclared, playerId, null, null, OneEntryMap("attackers", TextMap(attackMap)), EventCause.PlayerAction(playerId, null)));
    }

    /// <summary>Declares a defending player's blockers; <paramref name="blockers"/> is a list of blocker and attacker maps.</summary>
    internal RulesResult<GameState> DeclareBlockers(string playerId, RulesValue blockers)
    {
        if (Combat.Phase != CombatPhase.DeclareBlockers)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.NotDeclaringBlockers);
        }

        if (!Combat.RequiredBlockerPlayerIds.Contains(playerId, StringComparer.Ordinal))
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.NotDefendingPlayer);
        }

        if (Combat.DeclaredBlockerPlayerIds.Contains(playerId, StringComparer.Ordinal))
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.BlockersAlreadyDeclared);
        }

        if (ReadPairs(blockers, BlockerIdKey, AttackerIdKey) is not { } rows)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.UnexpectedActionArgs);
        }

        if (rows.Select(static row => row.First).Distinct(StringComparer.Ordinal).Count() != rows.Length)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.DuplicateBlocker);
        }

        if (rows.Select(static row => row.Second).Distinct(StringComparer.Ordinal).Count() != rows.Length)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.MultipleBlockersUnsupported);
        }

        foreach (var (blockerId, attackerId) in rows)
        {
            if (BlockError(playerId, blockerId, attackerId) is { } error)
            {
                return RulesResult.Failure<GameState>(error);
            }
        }

        var blockMap = SortedKeyed.From(rows.Select(static row => KeyValuePair.Create(row.First, row.Second)));
        var game = this with
        {
            Combat = Combat with
            {
                Blockers = Combat.Blockers.SetItems(blockMap),
                DeclaredBlockerPlayerIds = Combat.DeclaredBlockerPlayerIds.Add(playerId),
            },
        };
        return RulesResult.Success(game.AppendEvent(GameEventTypes.BlockersDeclared, playerId, null, null, OneEntryMap("blockers", TextMap(blockMap)), EventCause.PlayerAction(playerId, null)));
    }

    /// <summary>
    /// Deals combat damage once every defending player has declared blockers. All combat damage is
    /// dealt at once: unblocked attackers damage their defending player (and count as commander
    /// damage for a commander), and each blocked pair damages each other. Then players with 21 or
    /// more damage from one commander lose, and state-based actions run once.
    /// </summary>
    internal RulesResult<GameState> AssignCombatDamage()
    {
        if (Combat.Phase != CombatPhase.DeclareBlockers)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.CombatDamageUnavailable);
        }

        if (!AllDefendersDeclared)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.BlockersNotDeclared);
        }

        var game = this;
        foreach (var attackerId in Combat.AttackOrder)
        {
            if (FindBattlefieldObject(attackerId) is not { } attacker ||
                !Combat.Attackers.TryGetValue(attackerId, out var defenderId))
            {
                continue;
            }

            var attackerDamage = Math.Max(CurrentPower(attacker), 0);
            var attackerCause = EventCause.Combat(attacker);
            var blockerId = Combat.Blockers.FirstOrDefault(entry => string.Equals(entry.Value, attackerId, StringComparison.Ordinal)).Key;
            if (blockerId is null)
            {
                game = game.DamagePlayer(defenderId, attacker, attackerDamage, attackerCause).AppendEvent(
                    GameEventTypes.CombatDamageDealt,
                    attacker.ControllerId,
                    attacker.Id,
                    null,
                    RulesValue.Map([(DefendingPlayerIdKey, defenderId), ("damage", attackerDamage)]),
                    attackerCause);
                continue;
            }

            if (FindBattlefieldObject(blockerId) is not { } blocker)
            {
                // A blocked attacker whose blocker left deals no damage: it stays blocked.
                continue;
            }

            var blockerDamage = Math.Max(CurrentPower(blocker), 0);
            game = game.DamageObject(attacker.Id, blockerDamage, EventCause.Combat(blocker)).DamageObject(blocker.Id, attackerDamage, attackerCause).AppendEvent(
                GameEventTypes.CombatDamageDealt,
                attacker.ControllerId,
                attacker.Id,
                null,
                RulesValue.Map([(BlockerIdKey, blocker.Id), ("attacker_damage", attackerDamage), ("blocker_damage", blockerDamage)]),
                attackerCause);
        }

        game = (game with { Combat = game.Combat with { Phase = CombatPhase.Complete } })
            .AppendEvent(GameEventTypes.CombatDamageAssigned, game.ActivePlayerId, null, null, RulesValue.EmptyMap, EventCause.Combat(null))
            .ApplyCommanderDamageLosses();
        return RulesResult.Success(game.CheckStateBasedActions());
    }

    /// <summary>True when every defending player has declared blockers.</summary>
    internal bool AllDefendersDeclared =>
        Combat.RequiredBlockerPlayerIds.All(playerId => Combat.DeclaredBlockerPlayerIds.Contains(playerId, StringComparer.Ordinal));

    /// <summary>Why <paramref name="attackerId"/> cannot attack <paramref name="defenderId"/>; null when it can.</summary>
    internal string? AttackError(string playerId, string attackerId, string defenderId, ImmutableSortedDictionary<string, string> declared)
    {
        if (!Players.ContainsKey(defenderId))
        {
            return RulesErrorCodes.UnknownDefendingPlayer;
        }

        if (string.Equals(defenderId, playerId, StringComparison.Ordinal))
        {
            return RulesErrorCodes.SelfAttack;
        }

        if (IsLost(defenderId))
        {
            return RulesErrorCodes.DefendingPlayerLost;
        }

        if (declared.ContainsKey(attackerId))
        {
            return RulesErrorCodes.DuplicateAttacker;
        }

        return OwnBattlefieldObject(playerId, attackerId) is { } attacker ? CannotAttackReason(attacker) : RulesErrorCodes.ObjectNotOnBattlefield;
    }

    /// <summary>Why the creature cannot attack at all; null when it can.</summary>
    internal string? CannotAttackReason(GameObject attacker) =>
        attacker.Tapped ? RulesErrorCodes.AttackerTapped
        : attacker.SummoningSick ? RulesErrorCodes.SummoningSick
        : HasKeyword(attacker, "defender") ? RulesErrorCodes.DefenderCannotAttack
        : !attacker.Characteristics.IsCreature ? RulesErrorCodes.AttackerNotCreature
        : null;

    /// <summary>Why <paramref name="blockerId"/> cannot block <paramref name="attackerId"/>; null when it can.</summary>
    internal string? BlockError(string playerId, string blockerId, string attackerId)
    {
        if (!Combat.Attackers.TryGetValue(attackerId, out var defenderId))
        {
            return RulesErrorCodes.UnknownAttacker;
        }

        if (!string.Equals(defenderId, playerId, StringComparison.Ordinal))
        {
            return RulesErrorCodes.NotDefendingPlayer;
        }

        if (OwnBattlefieldObject(playerId, blockerId) is not { } blocker)
        {
            return RulesErrorCodes.ObjectNotOnBattlefield;
        }

        if (FindBattlefieldObject(attackerId) is not { } attacker)
        {
            return RulesErrorCodes.UnknownAttacker;
        }

        if (blocker.Tapped)
        {
            return RulesErrorCodes.BlockerTapped;
        }

        if (!blocker.Characteristics.IsCreature)
        {
            return RulesErrorCodes.BlockerNotCreature;
        }

        return HasKeyword(attacker, "flying") && !HasKeyword(blocker, "flying") && !HasKeyword(blocker, "reach")
            ? RulesErrorCodes.BlockerLacksFlyingOrReach
            : null;
    }

    private GameObject? OwnBattlefieldObject(string playerId, string objectId) =>
        Players.TryGetValue(playerId, out var player)
            ? player.Zones.Battlefield.FirstOrDefault(card => string.Equals(card.Id, objectId, StringComparison.Ordinal))
            : null;

    /// <summary>Combat damage to a player, also recorded as commander damage when a commander deals it.</summary>
    private GameState DamagePlayer(string playerId, GameObject attacker, long damage, EventCause cause)
    {
        if (!Players.TryGetValue(playerId, out var player))
        {
            return this;
        }

        var game = LowerLife(player, damage, cause);
        if (attacker.CommanderDesignationId is not { } designationId)
        {
            return game;
        }

        var byCommander = game.Commander.Damage.TryGetValue(playerId, out var existing) ? existing : SortedKeyed.Empty<long>();
        var total = (byCommander.TryGetValue(designationId, out var dealt) ? dealt : 0) + damage;
        return game with
        {
            Commander = game.Commander with { Damage = game.Commander.Damage.SetItem(playerId, byCommander.SetItem(designationId, total)) },
        };
    }

    /// <summary>
    /// A player who has taken 21 or more combat damage from one commander loses (rule 704.6c). The
    /// loss's origin is a combat cause naming the commander, which is still on the battlefield
    /// because the loss is applied before the state-based check.
    /// </summary>
    private GameState ApplyCommanderDamageLosses()
    {
        var game = this;
        foreach (var (playerId, byCommander) in Commander.Damage)
        {
            foreach (var (designationId, damage) in byCommander)
            {
                if (damage >= CommanderDamageLimit && game.Players.ContainsKey(playerId) && !game.IsLost(playerId))
                {
                    var commander = game.BattlefieldObjects().FirstOrDefault(card => string.Equals(card.CommanderDesignationId, designationId, StringComparison.Ordinal));
                    var cause = EventCause.StateBased(commander is null ? null : EventCause.Combat(commander));
                    game = game.LosePlayer(playerId, "commander_damage_loss", OneEntryMap("commander_designation_id", designationId), cause)
                        .FinishIfDecided()
                        .NormalizePriorityAfterStateBasedActions();
                }
            }
        }

        return game;
    }

    /// <summary>
    /// Reads a list of two-key text maps, such as attacker and defending-player rows. Null when the
    /// value is not a list of maps with exactly those two text entries.
    /// </summary>
    private static ImmutableArray<(string First, string Second)>? ReadPairs(RulesValue value, string firstKey, string secondKey)
    {
        if (value is not RulesList list)
        {
            return null;
        }

        var rows = ImmutableArray.CreateBuilder<(string, string)>(list.Items.Length);
        foreach (var item in list.Items)
        {
            if (item is not RulesMap map ||
                map.Entries.Count != 2 ||
                !map.Entries.TryGetValue(firstKey, out var first) ||
                !map.Entries.TryGetValue(secondKey, out var second) ||
                first is not RulesText { Value: var firstText } ||
                second is not RulesText { Value: var secondText })
            {
                return null;
            }

            rows.Add((firstText, secondText));
        }

        return rows.MoveToImmutable();
    }

    private static RulesMap TextMap(ImmutableSortedDictionary<string, string> entries) =>
        RulesValue.Map(entries.Select(static entry => KeyValuePair.Create(entry.Key, (RulesValue)entry.Value)));
}
