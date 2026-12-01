using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>Casting spells from the hand and the command zone.</summary>
public sealed partial record GameState
{
    private const string XValueInput = "x_value";
    private const string LibraryCardInput = "library_card_id";
    private const string TargetsArg = "targets";

    /// <summary>
    /// Casts the spell <paramref name="args"/> names (<c>object_id</c>, <c>source_zone</c>, and any
    /// targets, X value, or library card), paying its cost from the mana pool.
    /// </summary>
    internal RulesResult<GameState> CastSpell(string playerId, RulesMap args)
    {
        if ((PriorityActionError(playerId) ?? DrawStepPendingError(playerId)) is { } error)
        {
            return RulesResult.Failure<GameState>(error);
        }

        if (Text(args, "object_id") is not { } objectId)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.InvalidTrustedInput);
        }

        if (CastSourceZone(args) is not { } sourceZone)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.UnsupportedCastSourceZone);
        }

        var player = Players[playerId];
        var source = sourceZone == Zone.Command ? player.Zones.Command : player.Zones.Hand;
        if (!TryTakeObject(source, objectId, out var card, out var rest))
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.ObjectNotInHand);
        }

        if (CastabilityError(playerId, card, sourceZone) is { } castError)
        {
            return RulesResult.Failure<GameState>(castError);
        }

        return ReadCastTargets(playerId, card, args).Then(targets => CastInputError(playerId, card, sourceZone, args) is { } inputError
            ? RulesResult.Failure<GameState>(inputError)
            : PayCastingCost(playerId, card, sourceZone, args).Then(paid =>
            {
                var game = paid.RecordZoneChange(card, Zone.Stack, ZoneChangeReason.Cast, EventCause.PlayerAction(playerId, card))
                    .RecordCommanderCast(playerId, card, sourceZone);
                var spell = MoveToZone(card, Zone.Stack);
                var xValue = XValueRequired(card) ? ReadXValue(args) : null;
                var item = new StackItem
                {
                    Id = "stack:" + game.Events.Count.ToString(CultureInfo.InvariantCulture) + ":" + spell.Id,
                    Type = StackItemType.Spell,
                    ControllerId = playerId,
                    OwnerId = spell.OwnerId,
                    Card = spell,
                    SourceObjectId = spell.Id,
                    Payload = new StackPayload
                    {
                        CardId = spell.CardId,
                        SourceZone = sourceZone,
                        CommanderDesignationId = spell.CommanderDesignationId,
                        Targets = targets,
                        SelectedLibraryCardId = SpellSearchEffect(card) is null ? null : Text(args, LibraryCardInput),
                        XValue = xValue,
                        Capability = spell.Characteristics.Capability,
                        Effects = spell.Characteristics.Effects,
                        Abilities = spell.Characteristics.Abilities,
                    },
                };

                var caster = game.Players[playerId];
                var zones = sourceZone == Zone.Command ? caster.Zones with { Command = rest } : caster.Zones with { Hand = rest };
                game = game.WithPlayer(caster with { Zones = zones }) with
                {
                    Stack = game.Stack.Insert(0, item),
                    PriorityPassPlayerIds = [],
                };
                return RulesResult.Success(game.AppendEvent(
                    GameEventTypes.SpellCast,
                    playerId,
                    spell.Id,
                    Zone.Stack,
                    RulesValue.Map(
                    [
                        ("card_id", spell.CardId),
                        ("source_zone", CanonicalNames.Of(sourceZone)),
                        ("commander_designation_id", spell.CommanderDesignationId),
                        ("targets", RulesValue.List(targets.Select(static target => (RulesValue)TargetValue(target)))),
                        ("x_value", xValue is { } x ? (RulesValue)x : RulesValue.Null),
                        ("stack_item_id", item.Id),
                    ]),
                    EventCause.PlayerAction(playerId, spell)));
            }));
    }

    /// <summary>
    /// True when the player may cast <paramref name="card"/> from <paramref name="sourceZone"/> now:
    /// the shared priority checks pass, no draw is pending, the card is castable from that zone at
    /// this timing, the pool pays its cost, and every input it needs has an option.
    /// </summary>
    internal bool CastLegal(string playerId, GameObject card, Zone sourceZone) =>
        PriorityActionError(playerId) is null &&
        !DrawStepPending(playerId) &&
        CastabilityError(playerId, card, sourceZone) is null &&
        CastPayable(playerId, card, sourceZone) &&
        CastInputs(playerId, card, sourceZone).All(static input => !input.Required || !input.Options.IsEmpty);

    /// <summary>The caller inputs a cast takes: an X value when the spell needs one, and a library card for a search.</summary>
    internal ImmutableArray<ActionInput> CastInputs(string playerId, GameObject card, Zone sourceZone)
    {
        var inputs = ImmutableArray.CreateBuilder<ActionInput>();
        if (XValueRequired(card))
        {
            var values = PayableXValues(playerId, card, sourceZone);
            inputs.Add(new ActionInput
            {
                Key = XValueInput,
                Kind = "integer",
                Min = 0,
                Max = values.IsEmpty ? null : values[^1],
                Options = [.. values.Select(static value => new ActionInputOption
                {
                    Id = value.ToString(CultureInfo.InvariantCulture),
                    Label = XLabel(value),
                    Value = value,
                })],
                Visibility = InputVisibility.Controller,
            });
        }

        if (SpellSearchEffect(card) is { } search)
        {
            inputs.Add(LibraryCardChoiceInput(playerId, search.Selector));
        }

        return inputs.ToImmutable();
    }

    /// <summary>Why the card cannot be cast from the zone at this timing, ignoring its cost; null when it can.</summary>
    private string? CastabilityError(string playerId, GameObject card, Zone sourceZone)
    {
        if (IsLand(card))
        {
            return RulesErrorCodes.NotCastableLand;
        }

        if (!card.Characteristics.IsCastable)
        {
            return RulesErrorCodes.UnsupportedCast;
        }

        if (sourceZone == Zone.Command)
        {
            if (!string.Equals(card.OwnerId, playerId, StringComparison.Ordinal))
            {
                return RulesErrorCodes.NotCommanderOwner;
            }

            if (card.CommanderDesignationId is not { } designationId)
            {
                return RulesErrorCodes.NotCommander;
            }

            if (!Commander.Tax.ContainsKey(designationId))
            {
                return RulesErrorCodes.UnknownCommanderDesignation;
            }

            if (!IsNonlandPermanentCard(card))
            {
                return RulesErrorCodes.UnsupportedCommanderCardType;
            }
        }

        if (IsInstantSpeed(card))
        {
            return null;
        }

        return !string.Equals(ActivePlayerId, playerId, StringComparison.Ordinal) ? RulesErrorCodes.NotActivePlayer
            : Turn.Phase != TurnPhase.Main ? RulesErrorCodes.NotMainPhase
            : !Stack.IsEmpty ? RulesErrorCodes.StackNotEmpty
            : null;
    }

    /// <summary>A spell's timing: its own, or instant for an Instant and sorcery otherwise.</summary>
    private static bool IsInstantSpeed(GameObject card) => card.Characteristics.SpellTiming switch
    {
        "instant" => true,
        "sorcery" => false,
        _ => HasCardType(card, "Instant"),
    };

    /// <summary>The cast's source zone: the hand unless <c>source_zone</c> names the command zone; null for any other value.</summary>
    private static Zone? CastSourceZone(RulesMap args) =>
        !args.Entries.TryGetValue("source_zone", out var value) || value is RulesNull ? Zone.Hand
        : value is RulesText { Value: "hand" } ? Zone.Hand
        : value is RulesText { Value: "command" } ? Zone.Command
        : null;

    /// <summary>
    /// Reads the cast's targets. An untargeted spell takes none; a targeted spell takes exactly one,
    /// which must be among its current legal targets.
    /// </summary>
    private RulesResult<ImmutableArray<Target>> ReadCastTargets(string playerId, GameObject card, RulesMap args)
    {
        args.Entries.TryGetValue(TargetsArg, out var value);
        var requirement = TargetRequirementOf(card);
        if (requirement is null)
        {
            return value is null or RulesNull or RulesList { Items.IsEmpty: true }
                ? RulesResult.Success(ImmutableArray<Target>.Empty)
                : RulesResult.Failure<ImmutableArray<Target>>(RulesErrorCodes.UnexpectedTargets);
        }

        if (requirement.Type == TargetRequirementType.Unsupported)
        {
            return RulesResult.Failure<ImmutableArray<Target>>(RulesErrorCodes.UnsupportedTargetRequirement);
        }

        if (value is not RulesList { Items: [var chosen] })
        {
            return RulesResult.Failure<ImmutableArray<Target>>(RulesErrorCodes.TargetRequired);
        }

        return TryReadTarget(chosen, out var target) && TargetOptions(playerId, requirement).Contains(target)
            ? RulesResult.Success(ImmutableArray.Create(target))
            : RulesResult.Failure<ImmutableArray<Target>>(RulesErrorCodes.IllegalTarget);
    }

    /// <summary>Checks the X value and library-card inputs: each is required when the spell needs it and rejected otherwise.</summary>
    private string? CastInputError(string playerId, GameObject card, Zone sourceZone, RulesMap args)
    {
        if (XValueRequired(card))
        {
            if (!args.Entries.TryGetValue(XValueInput, out var x) || x is RulesNull)
            {
                return RulesErrorCodes.XValueRequired;
            }

            if (x is not RulesInteger { Value: var xValue } || !PayableXValues(playerId, card, sourceZone).Contains(xValue))
            {
                return RulesErrorCodes.InvalidXValue;
            }
        }
        else if (args.Entries.ContainsKey(XValueInput))
        {
            return RulesErrorCodes.UnexpectedActionArgs;
        }

        return SpellSearchEffect(card) is { } search
            ? LibraryCardChoiceError(playerId, search.Selector, args)
            : args.Entries.ContainsKey(LibraryCardInput) ? RulesErrorCodes.UnexpectedActionArgs : null;
    }

    /// <summary>Pays the cast's cost, X included, from the caster's pool.</summary>
    private RulesResult<GameState> PayCastingCost(string playerId, GameObject card, Zone sourceZone, RulesMap args) =>
        CastingCost(playerId, card, sourceZone, XValueRequired(card) ? ReadXValue(args) ?? 0 : 0).Then(cost =>
        {
            if (cost is null)
            {
                return RulesResult.Success(this);
            }

            var paid = ManaPayment.Pay(cost, ManaPoolOf(playerId), CastCardTypes(card));
            return paid.IsSuccess
                ? RulesResult.Success(this with { ManaPools = ManaPools.SetItem(playerId, paid.Value) })
                : RulesResult.Failure<GameState>(paid.Error);
        });

    private static long? ReadXValue(RulesMap args) =>
        args.Entries.TryGetValue(XValueInput, out var value) && value is RulesInteger { Value: >= 0 } x ? x.Value : null;

    /// <summary>
    /// A spell needs an X value when its printed cost has <c>{X}</c> and it makes a target player
    /// draw X cards.
    /// </summary>
    private static bool XValueRequired(GameObject card) =>
        card.Characteristics.ManaCost is { } manaCost &&
        manaCost.Contains("{X}", StringComparison.Ordinal) &&
        card.Characteristics.Effects.OfType<DrawCardsEffect>().Any(static draw =>
            draw is { AmountIsX: true, Recipient: "target_player", Target: "player" });

    /// <summary>The spell's library search, if it has one.</summary>
    private static SearchLibraryToBattlefieldEffect? SpellSearchEffect(GameObject card) =>
        card.Characteristics.Effects.OfType<SearchLibraryToBattlefieldEffect>().FirstOrDefault();
}
