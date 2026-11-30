using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>Priority in APNAP order, the draw step, and turn and step advancement.</summary>
public sealed partial record GameState
{
    private const string StaticUntapScope = "controller_artifacts";
    private const string StaticUntapTiming = "each_other_player_untap_step";

    /// <summary>Draws the active player's draw-step card.</summary>
    internal RulesResult<GameState> Draw(string playerId)
    {
        if (PriorityActionError(playerId) is { } error)
        {
            return RulesResult.Failure<GameState>(error);
        }

        if (!DrawStepPending(playerId))
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.NotDrawStep);
        }

        var player = Players[playerId];
        if (player.Zones.Library.IsEmpty)
        {
            // The draw is taken and fails; the next state-based-action check makes the player lose.
            var attempted = this with
            {
                Turn = Turn with
                {
                    DrawStepDrawn = true,
                    EmptyLibraryDrawPlayerIds = AppendUnique(Turn.EmptyLibraryDrawPlayerIds, playerId),
                },
                PriorityPassPlayerIds = [],
            };
            return RulesResult.Success(attempted.AppendEvent(GameEventTypes.EmptyLibraryDraw, playerId, null, Zone.Library, RulesValue.EmptyMap, EventCause.TurnRule(null, null)));
        }

        var drawn = MoveToZone(player.Zones.Library[0], Zone.Hand);
        var zones = player.Zones with { Library = player.Zones.Library.RemoveAt(0), Hand = player.Zones.Hand.Insert(0, drawn) };
        var game = WithPlayer(player with { Zones = zones }) with
        {
            Turn = Turn with { DrawStepDrawn = true },
            PriorityPassPlayerIds = [],
        };
        return RulesResult.Success(game.AppendEvent(GameEventTypes.CardDrawn, playerId, drawn.Id, Zone.Hand, OneEntryMap("card_id", drawn.CardId), EventCause.TurnRule(null, null)));
    }

    /// <summary>
    /// Passes priority, binding any resolution choice in <paramref name="args"/>. When every living
    /// player has passed in succession, the top stack item resolves or, on an empty stack, the step
    /// advances.
    /// </summary>
    internal RulesResult<GameState> PassPriority(string playerId, RulesMap args)
    {
        var error = PriorityActionError(playerId)
                    ?? (DrawStepPending(playerId) ? RulesErrorCodes.DrawStepPending : null)
                    ?? (CombatDeclarationPending ? RulesErrorCodes.CombatDeclarationPending : null);
        if (error is not null)
        {
            return RulesResult.Failure<GameState>(error);
        }

        // With no stack item there is no resolution choice to bind, so a pass takes no arguments.
        var bound = Stack.IsEmpty
            ? args.Entries.IsEmpty ? RulesResult.Success(this) : RulesResult.Failure<GameState>(RulesErrorCodes.UnexpectedActionArgs)
            : BindPriorityPassInputs(playerId, args);
        return bound.Then(game => RulesResult.Success(game.RecordPass(playerId)));
    }

    /// <summary>
    /// Living players in active-player, non-active-player order. When the active player has lost,
    /// the order starts from the next living player after their seat.
    /// </summary>
    internal ImmutableArray<string> ApnapOrder()
    {
        var living = LivingPlayerIds();
        var startIndex = living.IndexOf(LivingActivePlayerId() ?? string.Empty, StringComparer.Ordinal);
        return startIndex < 0 ? living : [.. living.Skip(startIndex).Concat(living.Take(startIndex))];
    }

    /// <summary>
    /// True when the player is the living active player and their draw-step draw has not happened.
    /// A draw step whose active player has lost owes no draw, so the remaining players can advance.
    /// </summary>
    internal bool DrawStepPending(string playerId) =>
        string.Equals(ActivePlayerId, playerId, StringComparison.Ordinal) &&
        !ActivePlayerHasLeft &&
        Turn.Phase == TurnPhase.Beginning &&
        Turn.Step == TurnStep.Draw &&
        !Turn.DrawStepDrawn;

    /// <summary>
    /// The checks every priority action shares: a game still in progress (the same gate
    /// <see cref="RulesEngine.LegalActions"/> applies), priority, a known living player, and setup closed.
    /// </summary>
    private string? PriorityActionError(string playerId)
    {
        if (Status != GameStatus.Waiting)
        {
            return RulesErrorCodes.GameNotActive;
        }

        if (!string.Equals(PriorityPlayerId, playerId, StringComparison.Ordinal))
        {
            return RulesErrorCodes.NotPriorityPlayer;
        }

        if (!Players.ContainsKey(playerId))
        {
            return RulesErrorCodes.UnknownPlayer;
        }

        if (IsLost(playerId))
        {
            return RulesErrorCodes.PlayerLost;
        }

        return SetupOpen ? RulesErrorCodes.SetupPhaseOpen : null;
    }

    /// <summary>
    /// Records a pass. Once every living player has passed in succession the round completes and
    /// priority returns to the active player; otherwise it moves to the next living player.
    /// </summary>
    private GameState RecordPass(string playerId)
    {
        var game = AppendEvent(GameEventTypes.PriorityPassed, playerId, null, null, RulesValue.EmptyMap, EventCause.PlayerAction(playerId, null));
        game = game with
        {
            PriorityPassPlayerIds = game.PriorityPassPlayerIds.Contains(playerId, StringComparer.Ordinal)
                ? game.PriorityPassPlayerIds
                : game.PriorityPassPlayerIds.Add(playerId),
        };

        if (game.PriorityPassPlayerIds.Length < game.LivingPlayerIds().Length)
        {
            return game with { PriorityPlayerId = game.NextLivingPlayerAfter(game.PriorityPlayerId) };
        }

        var resolved = game.ResolvePriorityRound();
        return resolved with { PriorityPlayerId = resolved.LivingActivePlayerId(), PriorityPassPlayerIds = [] };
    }

    /// <summary>True when there is no active player or the active player has lost.</summary>
    private bool ActivePlayerHasLeft =>
        ActivePlayerId is null || !Players.TryGetValue(ActivePlayerId, out var active) || active.HasLost;

    /// <summary>Moves an empty-stack priority round to the next step, emitting the advance when the turn changes.</summary>
    private GameState AdvanceEmptyStackTurnStep()
    {
        var from = Turn;
        var game = NextEmptyStackTurnStep();
        if (game.Turn == from)
        {
            return game;
        }

        return game.AppendEvent(
            GameEventTypes.TurnStepAdvanced,
            game.ActivePlayerId,
            null,
            null,
            RulesValue.Map([("from", TurnValue(from)), ("to", TurnValue(game.Turn)), ("active_player_id", game.ActivePlayerId)]),
            EventCause.TurnRule(null, null));
    }

    private GameState NextEmptyStackTurnStep() => (Turn.Phase, Turn.Step) switch
    {
        (TurnPhase.Beginning, TurnStep.Upkeep) => WithTurnStep(TurnPhase.Beginning, TurnStep.Draw),
        (TurnPhase.Beginning, TurnStep.Draw) => Turn.DrawStepDrawn || ActivePlayerHasLeft
            ? WithTurnStep(TurnPhase.Main, TurnStep.PrecombatMain)
            : this,
        (TurnPhase.Main, TurnStep.PrecombatMain) => WithTurnStep(TurnPhase.Combat, TurnStep.BeginningOfCombat),
        (TurnPhase.Combat, TurnStep.BeginningOfCombat) => Combat.Phase == CombatPhase.None
            ? StartCombatDeclarations()
            : WithTurnStep(TurnPhase.Main, TurnStep.PostcombatMain),
        (TurnPhase.Main, TurnStep.PostcombatMain) => WithTurnStep(TurnPhase.Ending, TurnStep.EndStep),
        (TurnPhase.Ending, TurnStep.EndStep) => BeginNextTurn(),
        _ => WithTurnStep(TurnPhase.Main, TurnStep.PrecombatMain),
    };

    /// <summary>
    /// Starts the next living player's turn: marked damage clears, combat and land plays reset, the
    /// new active player's permanents untap, and static artifact untaps apply for the other players.
    /// </summary>
    private GameState BeginNextTurn()
    {
        var activePlayerId = NextLivingPlayerAfter(ActivePlayerId);
        var game = ClearMarkedDamage() with
        {
            ActivePlayerId = activePlayerId,
            Combat = new CombatState { Phase = CombatPhase.None },
            LandPlays = SortedKeyed.Empty<long>(),
        };

        if (activePlayerId is not null)
        {
            game = game.UntapPermanents(activePlayerId);
            foreach (var playerId in TurnOrder.Where(id => !string.Equals(id, activePlayerId, StringComparison.Ordinal)))
            {
                if (game.ControlsStaticArtifactUntap(playerId))
                {
                    game = game.UntapArtifactsForStaticEffect(playerId);
                }
            }
        }

        return game.WithTurnStep(TurnPhase.Beginning, TurnStep.Upkeep, Turn.Number + 1);
    }

    /// <summary>Removes the marked damage from every permanent, and the recorded cause with it.</summary>
    private GameState ClearMarkedDamage() =>
        this with
        {
            Players = SortedKeyed.From(Players.Select(static entry => KeyValuePair.Create(
                entry.Key,
                entry.Value with
                {
                    Zones = entry.Value.Zones with { Battlefield = [.. entry.Value.Zones.Battlefield.Select(static card => card with { Damage = 0, DamageCause = null })] },
                }))),
        };

    /// <summary>Untaps the player's permanents and ends their summoning sickness.</summary>
    private GameState UntapPermanents(string playerId)
    {
        if (!Players.TryGetValue(playerId, out var player))
        {
            return this;
        }

        long count = player.Zones.Battlefield.Count(static card => card.Tapped);
        var battlefield = player.Zones.Battlefield.Select(static card => card with { Tapped = false, SummoningSick = false });
        var game = WithPlayer(player with { Zones = player.Zones with { Battlefield = [.. battlefield] } });
        return count == 0
            ? game
            : game.AppendEvent(GameEventTypes.PermanentsUntapped, playerId, null, Zone.Battlefield, OneEntryMap("count", count), EventCause.TurnRule(null, null));
    }

    private bool ControlsStaticArtifactUntap(string playerId) => StaticArtifactUntapSource(playerId) is not null;

    /// <summary>
    /// The first permanent, in the player's battlefield order, with the static artifact untap; the
    /// event credits it alone even when another also has the effect.
    /// </summary>
    private GameObject? StaticArtifactUntapSource(string playerId) =>
        Players.TryGetValue(playerId, out var player)
            ? player.Zones.Battlefield.FirstOrDefault(static card => card.Characteristics.Effects.OfType<StaticUntapEffect>().Any(static effect =>
                string.Equals(effect.Scope, StaticUntapScope, StringComparison.Ordinal) &&
                string.Equals(effect.Timing, StaticUntapTiming, StringComparison.Ordinal)))
            : null;

    /// <summary>Untaps the player's tapped artifacts, leaving summoning sickness unchanged.</summary>
    private GameState UntapArtifactsForStaticEffect(string playerId)
    {
        var source = StaticArtifactUntapSource(playerId);
        var player = Players[playerId];
        long count = player.Zones.Battlefield.Count(static card => card.Tapped && IsArtifact(card));
        var battlefield = player.Zones.Battlefield.Select(static card => card.Tapped && IsArtifact(card) ? card with { Tapped = false } : card);
        var game = WithPlayer(player with { Zones = player.Zones with { Battlefield = [.. battlefield] } });
        return count == 0
            ? game
            : game.AppendEvent(
                GameEventTypes.PermanentsUntapped,
                playerId,
                null,
                Zone.Battlefield,
                RulesValue.Map([("count", count), ("reason", "static_untap"), ("scope", StaticUntapScope)]),
                EventCause.TurnRule(source, "static_untap"));
    }

    /// <summary>Moves to a step, keeping the turn number unless one is given, and empties every mana pool.</summary>
    private GameState WithTurnStep(TurnPhase phase, TurnStep step, long? number = null) =>
        (this with
        {
            Turn = new TurnState
            {
                Number = number ?? Turn.Number,
                Phase = phase,
                Step = step,
                EmptyLibraryDrawPlayerIds = Turn.EmptyLibraryDrawPlayerIds,
            },
        }).ClearManaPools();

    /// <summary>A one-entry map, built from an immutable array rather than a compiler-generated list.</summary>
    internal static RulesMap OneEntryMap(string key, RulesValue value) => RulesValue.Map(ImmutableArray.Create((key, value)));

    /// <summary>The player's entry in a per-player count, or 0 when the player has none.</summary>
    internal static long CountFor(ImmutableSortedDictionary<string, long> counts, string playerId) =>
        counts.TryGetValue(playerId, out var count) ? count : 0;

    private static RulesMap TurnValue(TurnState turn) =>
        RulesValue.Map([("number", turn.Number), ("phase", CanonicalNames.Of(turn.Phase)), ("step", CanonicalNames.Of(turn.Step))]);
}
