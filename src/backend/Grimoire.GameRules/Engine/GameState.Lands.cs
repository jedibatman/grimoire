using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>Land plays and entry conditions.</summary>
public sealed partial record GameState
{
    private const string RevealCardInput = "reveal_card_id";
    private const string PayLifeInput = "pay_life";

    /// <summary>Plays the land <paramref name="args"/> names, with any reveal or life-payment entry choice.</summary>
    internal RulesResult<GameState> PlayLand(string playerId, RulesMap args)
    {
        if (LandPlayWindowError(playerId) is { } error)
        {
            return RulesResult.Failure<GameState>(error);
        }

        if (Text(args, "object_id") is not { } objectId)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.InvalidTrustedInput);
        }

        var player = Players[playerId];
        if (!TryTakeObject(player.Zones.Hand, objectId, out var card, out var hand))
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.ObjectNotInHand);
        }

        if (!IsLand(card))
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.NotLand);
        }

        return ReadLandEntry(card, player, hand, args).Then(entry =>
        {
            var entered = MoveToZone(card, Zone.Battlefield) with { Tapped = EntersTapped(card, player, entry.RevealedCardId, entry.LifePaid) };
            entered = entered.Characteristics.IsCreature ? entered with { SummoningSick = true } : entered;
            var lifePayment = EventCause.Cost(playerId, entered, EntryEffectName<EntersTappedUnlessPaysLifeEffect>(card));
            var played = player with
            {
                Life = player.Life - entry.LifePaid,
                LifeLossCause = entry.LifePaid > 0 ? lifePayment : player.LifeLossCause,
                Zones = player.Zones with { Hand = hand, Battlefield = player.Zones.Battlefield.Insert(0, entered) },
            };
            var game = WithPlayer(played) with
            {
                LandPlays = LandPlays.SetItem(playerId, CountFor(LandPlays, playerId) + 1),
                PriorityPassPlayerIds = [],
            };

            if (entry.RevealedCardId is { } revealedCardId)
            {
                game = game.AppendEvent(
                    GameEventTypes.CardRevealed,
                    playerId,
                    revealedCardId,
                    Zone.Hand,
                    RulesValue.Map([("reason", "land_entry"), ("source_object_id", entered.Id)]),
                    EventCause.Cost(playerId, entered, EntryEffectName<EntersTappedUnlessRevealsLandSubtypeEffect>(card)));
            }

            if (entry.LifePaid > 0)
            {
                game = game.AppendEvent(
                    GameEventTypes.LifePaid,
                    playerId,
                    entered.Id,
                    Zone.Battlefield,
                    RulesValue.Map([("amount", entry.LifePaid), ("reason", "land_entry")]),
                    lifePayment);
            }

            var play = EventCause.PlayerAction(playerId, entered);
            return RulesResult.Success(game.AppendEvent(GameEventTypes.LandPlayed, playerId, entered.Id, Zone.Battlefield, OneEntryMap("card_id", entered.CardId), play)
                .PutEntersBattlefieldTriggersOnStack(entered, play));
        });
    }

    /// <summary>
    /// The entering object, tapped when it enters tapped or its entry condition is not met under
    /// <paramref name="controller"/>. No entry choice is made on this path, so a condition that needs
    /// one is not met.
    /// </summary>
    internal GameObject ApplyEntersTapped(GameObject card, PlayerState controller) =>
        EntersTapped(card, controller, null, 0) ? card with { Tapped = true } : card;

    /// <summary>
    /// Why the player cannot play a land now: the shared priority checks, a pending draw, not being
    /// the active player, outside a main phase, a nonempty stack, or this turn's land already played.
    /// </summary>
    internal string? LandPlayWindowError(string playerId) =>
        PriorityActionError(playerId)
        ?? DrawStepPendingError(playerId)
        ?? (!string.Equals(ActivePlayerId, playerId, StringComparison.Ordinal) ? RulesErrorCodes.NotActivePlayer : null)
        ?? (Turn.Phase != TurnPhase.Main ? RulesErrorCodes.NotMainPhase : null)
        ?? (!Stack.IsEmpty ? RulesErrorCodes.StackNotEmpty : null)
        ?? (CountFor(LandPlays, playerId) >= 1 ? RulesErrorCodes.LandPlayLimitReached : null);

    /// <summary>The caller inputs a land's entry condition offers: a land to reveal, or whether to pay life.</summary>
    internal ImmutableArray<ActionInput> LandEntryInputs(string playerId, GameObject land)
    {
        var inputs = ImmutableArray.CreateBuilder<ActionInput>();
        if (RevealSubtypes(land) is { IsEmpty: false } subtypes)
        {
            var candidates = Players[playerId].Zones.Hand
                .Where(card => !string.Equals(card.Id, land.Id, StringComparison.Ordinal) && IsRevealCandidate(card, subtypes));
            inputs.Add(new ActionInput
            {
                Key = RevealCardInput,
                Kind = "object_id",
                Required = false,
                Options = [.. StableSort.ByOrdinal(candidates, static card => card.Id).Select(CardChoiceOption)],
                Visibility = InputVisibility.Controller,
            });
        }

        if (EntryLifeCost(land) > 0)
        {
            inputs.Add(new ActionInput
            {
                Key = PayLifeInput,
                Kind = "boolean",
                Required = false,
                Options =
                [
                    new ActionInputOption { Id = "false", Label = "false", Value = false },
                    new ActionInputOption { Id = "true", Label = "true", Value = true },
                ],
                Visibility = InputVisibility.Controller,
            });
        }

        return inputs.ToImmutable();
    }

    /// <summary>A card as an input option: its object identifier, with its card identity and types as details.</summary>
    internal static ActionInputOption CardChoiceOption(GameObject card) => new()
    {
        Id = card.Id,
        Label = card.Name ?? card.CardId,
        Value = card.Id,
        Details = CardChoiceDetails(card),
    };

    /// <summary>A card's identity and types for an input option.</summary>
    internal static RulesMap CardChoiceDetails(GameObject card) => RulesValue.Map(
    [
        ("card_id", card.CardId),
        ("type_line", card.Characteristics.TypeLine),
        ("card_types", RulesValue.List(card.Characteristics.CardTypes.Select(static type => (RulesValue)type))),
        ("subtypes", RulesValue.List(card.Characteristics.Subtypes.Select(static subtype => (RulesValue)subtype))),
    ]);

    /// <summary>
    /// Whether an entering object enters tapped. <paramref name="revealedCardId"/> and
    /// <paramref name="lifePaid"/> are the entry choices a land play made.
    /// </summary>
    private bool EntersTapped(GameObject card, PlayerState controller, string? revealedCardId, long lifePaid)
    {
        if (card.Characteristics.EntersTapped)
        {
            return true;
        }

        // Any condition that does not hold taps it.
        var battlefield = controller.Zones.Battlefield;
        return card.Characteristics.EntersTappedUnless.Any(condition => condition switch
        {
            EntersTappedUnlessControllerControlsBasicLandsEffect basics =>
                basics.MinLands > 0 && battlefield.Count(IsBasicLand) < basics.MinLands,
            EntersTappedUnlessControllerControlsOtherLandsEffect others =>
                others.MinLands > 0 && battlefield.Count(IsLand) < others.MinLands,
            EntersTappedUnlessOpponentsControlLandsEffect opponents =>
                opponents.MinLands > 0 && OpponentBattlefieldObjects(controller.Id).Count(IsLand) < opponents.MinLands,
            EntersTappedUnlessPaysLifeEffect payment => payment.Life > 0 && lifePaid <= 0,
            EntersTappedUnlessControllerControlsLandSubtypeEffect subtype =>
                !subtype.LandSubtypes.IsDefaultOrEmpty && !battlefield.Any(land => IsRevealCandidate(land, subtype.LandSubtypes)),
            EntersTappedUnlessRevealsLandSubtypeEffect reveal => !reveal.LandSubtypes.IsDefaultOrEmpty && revealedCardId is null,
            _ => false,
        });
    }

    /// <summary>The land subtypes the first reveal condition accepts; empty when there is none.</summary>
    private static ImmutableArray<string> RevealSubtypes(GameObject card) =>
        card.Characteristics.EntersTappedUnless.OfType<EntersTappedUnlessRevealsLandSubtypeEffect>()
            .FirstOrDefault(static reveal => !reveal.LandSubtypes.IsDefaultOrEmpty) is { } condition
            ? condition.LandSubtypes
            : [];

    /// <summary>The kind of the land's entry condition of type <typeparamref name="T"/>, which asks for an entry payment.</summary>
    private static string? EntryEffectName<T>(GameObject land)
        where T : CapabilityEffect =>
        land.Characteristics.EntersTappedUnless.OfType<T>().FirstOrDefault() is { } condition ? EffectName(condition) : null;

    /// <summary>The life the first pay-life condition asks for; 0 when there is none.</summary>
    private static long EntryLifeCost(GameObject card) =>
        card.Characteristics.EntersTappedUnless.OfType<EntersTappedUnlessPaysLifeEffect>()
            .FirstOrDefault(static payment => payment.Life > 0) is { } condition
            ? condition.Life
            : 0;

    /// <summary>A land with one of the subtypes.</summary>
    private static bool IsRevealCandidate(GameObject card, ImmutableArray<string> subtypes) =>
        IsLand(card) && card.Characteristics.Subtypes.Any(subtype => subtypes.Contains(subtype, StringComparer.Ordinal));

    /// <summary>
    /// Reads a land play's entry choices. Only the inputs the land's entry condition offers are
    /// accepted; a revealed card must be another matching land in hand, and paying life needs
    /// enough life.
    /// </summary>
    private static RulesResult<(string? RevealedCardId, long LifePaid)> ReadLandEntry(
        GameObject land,
        PlayerState player,
        ImmutableArray<GameObject> restOfHand,
        RulesMap args)
    {
        var subtypes = RevealSubtypes(land);
        var lifeCost = EntryLifeCost(land);
        var accepted = args.Entries.Keys.All(key =>
            key == "object_id" || (key == RevealCardInput && !subtypes.IsEmpty) || (key == PayLifeInput && lifeCost > 0));
        if (!accepted)
        {
            return RulesResult.Failure<(string?, long)>(RulesErrorCodes.UnexpectedActionArgs);
        }

        string? revealed = null;
        if (args.Entries.TryGetValue(RevealCardInput, out var reveal) && reveal is not RulesNull)
        {
            if (reveal is not RulesText { Value: var revealId } ||
                !restOfHand.Any(card => string.Equals(card.Id, revealId, StringComparison.Ordinal) && IsRevealCandidate(card, subtypes)))
            {
                return RulesResult.Failure<(string?, long)>(RulesErrorCodes.InvalidRevealCardChoice);
            }

            revealed = revealId;
        }

        var lifePaid = 0L;
        if (args.Entries.TryGetValue(PayLifeInput, out var pay) && pay is not RulesNull)
        {
            if (pay is not RulesBoolean { Value: var paying })
            {
                return RulesResult.Failure<(string?, long)>(RulesErrorCodes.InvalidPayLifeChoice);
            }

            if (paying && player.Life < lifeCost)
            {
                return RulesResult.Failure<(string?, long)>(RulesErrorCodes.InsufficientLife);
            }

            lifePaid = paying ? lifeCost : 0;
        }

        return RulesResult.Success<(string?, long)>((revealed, lifePaid));
    }
}
