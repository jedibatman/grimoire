using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>Activated abilities and their costs, targets, and library-card choices.</summary>
public sealed partial record GameState
{
    private const string TargetObjectInput = "target_object_id";

    /// <summary>Activates the ability <paramref name="args"/> names, paying its costs.</summary>
    internal RulesResult<GameState> ActivateAbility(string playerId, RulesMap args)
    {
        if ((PriorityActionError(playerId) ?? DrawStepPendingError(playerId)) is { } error)
        {
            return RulesResult.Failure<GameState>(error);
        }

        if (ActivationSourceZone(args) is not { } sourceZone)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.UnsupportedActivatedSourceZone);
        }

        if (Text(args, "object_id") is not { } objectId || !TryReadIndex(args, out var abilityIndex))
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.InvalidTrustedInput);
        }

        var player = Players[playerId];
        var source = sourceZone == Zone.Hand ? player.Zones.Hand : player.Zones.Battlefield;
        if (!TryTakeObject(source, objectId, out var card, out var rest))
        {
            return RulesResult.Failure<GameState>(sourceZone == Zone.Hand ? RulesErrorCodes.ObjectNotInHand : RulesErrorCodes.ObjectNotOnBattlefield);
        }

        var abilities = ActivatedAbilitiesOf(card);
        if (abilityIndex >= abilities.Length)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.UnknownActivatedAbility);
        }

        var ability = abilities[(int)abilityIndex];
        var failure = ActivationZoneError(ability, sourceZone)
                      ?? ActivationInputError(playerId, ability, args)
                      ?? ActivationCostError(playerId, card, ability);
        if (failure is not null)
        {
            return RulesResult.Failure<GameState>(failure);
        }

        var game = this;
        if (ability.Cost.Mana is { } mana)
        {
            var paid = ManaPayment.Pay(mana, ManaPoolOf(playerId), null);
            if (!paid.IsSuccess)
            {
                return RulesResult.Failure<GameState>(paid.Error);
            }

            game = game with { ManaPools = ManaPools.SetItem(playerId, paid.Value) };
        }

        // The sacrifice or discard is recorded before the life payment and the ability's identifier.
        var payment = EventCause.Cost(playerId, card, null);
        var (afterSource, eventZone) = game.PayActivationSourceCost(playerId, card, sourceZone, ability, payment);
        var life = ActivationLifeCost(playerId, ability);
        if (life > 0)
        {
            afterSource = afterSource.PayLife(playerId, life, payment, null, null, OneEntryMap("amount", life));
        }

        var item = new StackItem
        {
            Id = "ability:" + afterSource.Events.Count.ToString(CultureInfo.InvariantCulture) + ":" + card.Id + ":" +
                 abilityIndex.ToString(CultureInfo.InvariantCulture),
            Type = StackItemType.ActivatedAbility,
            ControllerId = playerId,
            OwnerId = card.OwnerId,
            SourceObjectId = card.Id,
            Payload = new StackPayload
            {
                CardId = card.CardId,
                Ability = ability,
                AbilityIndex = abilityIndex,
                Effects = ability.Effects,
                SelectedLibraryCardId = Text(args, LibraryCardInput),
                SourceZone = ability.Zone,
                Targets = Text(args, TargetObjectInput) is { } targetId ? [new Target { Id = targetId, Type = TargetType.GameObject }] : [],
            },
        };

        game = afterSource with { Stack = afterSource.Stack.Insert(0, item), PriorityPassPlayerIds = [] };
        return RulesResult.Success(game.AppendEvent(
            GameEventTypes.ActivatedAbilityActivated,
            playerId,
            card.Id,
            eventZone,
            RulesValue.Map([("card_id", card.CardId), ("ability_index", abilityIndex), ("stack_item_id", item.Id)]),
            EventCause.PlayerAction(playerId, card)));
    }

    /// <summary>True when a library card matches a search selector.</summary>
    internal static bool SearchSelectorMatches(GameObject card, SearchSelector selector) => selector.Type switch
    {
        "basic_land" => card.Characteristics.IsBasicLand ||
                        (card.Characteristics.Supertypes.Contains("Basic", StringComparer.Ordinal) && HasCardType(card, LandType)),
        "land_subtype" => HasCardType(card, LandType) &&
                          !selector.LandSubtypes.IsDefaultOrEmpty &&
                          card.Characteristics.Subtypes.Any(subtype => selector.LandSubtypes.Contains(subtype, StringComparer.Ordinal)),
        _ => false,
    };

    /// <summary>An object's activated abilities, indexed among themselves.</summary>
    internal static ImmutableArray<ActivatedAbility> ActivatedAbilitiesOf(GameObject card) =>
        [.. card.Characteristics.Abilities.OfType<ActivatedAbility>()];

    /// <summary>
    /// True when the ability can be activated from <paramref name="sourceZone"/> now: the zone is
    /// its own, its costs can be paid, and every input it needs has an option.
    /// </summary>
    internal bool AbilityActivatable(string playerId, GameObject card, ActivatedAbility ability, Zone sourceZone) =>
        ActivationZoneError(ability, sourceZone) is null &&
        ActivationCostError(playerId, card, ability) is null &&
        ActivationInputs(playerId, ability).All(static input => !input.Required || !input.Options.IsEmpty);

    /// <summary>The caller inputs an ability takes: an artifact target, and a library card for a search.</summary>
    internal ImmutableArray<ActionInput> ActivationInputs(string playerId, ActivatedAbility ability)
    {
        var inputs = ImmutableArray.CreateBuilder<ActionInput>();
        if (ActivationTargetRequirement(ability) is { } requirement)
        {
            var options = TargetOptions(playerId, requirement)
                .Select(target => FindBattlefieldObject(target.Id))
                .OfType<GameObject>()
                .Select(static target => new ActionInputOption
                {
                    Id = target.Id,
                    Label = target.Name ?? target.CardId,
                    Value = target.Id,
                    Details = RulesValue.Map(CardChoiceDetails(target).Entries
                        .SetItem("controller_id", target.ControllerId)
                        .SetItem("tapped", target.Tapped)),
                });
            inputs.Add(new ActionInput
            {
                Key = TargetObjectInput,
                Kind = "object_id",
                Options = [.. options],
                Visibility = InputVisibility.Controller,
            });
        }

        if (ActivationSearchEffect(ability) is { } search)
        {
            inputs.Add(LibraryCardChoiceInput(playerId, search.Selector));
        }

        return inputs.ToImmutable();
    }

    /// <summary>The ability's cost as a legal action describes it.</summary>
    internal ActivationCostRequest AbilityCostRequest(string playerId, GameObject card, ActivatedAbility ability, long abilityIndex) => new()
    {
        ObjectId = card.Id,
        AbilityIndex = abilityIndex,
        Tap = ability.Cost.Tap,
        SacrificeSelf = ability.Cost.SacrificeSelf,
        DiscardSelf = ability.Cost.DiscardSelf,
        Mana = ability.Cost.Mana,
        Life = ActivationLifeCost(playerId, ability),
    };

    /// <summary>
    /// A library-card choice: the player's library cards that match the selector, by object
    /// identifier. The input is always optional: a search for a card with a stated quality may find
    /// nothing even when a matching card is there (rule 701.19b).
    /// </summary>
    internal ActionInput LibraryCardChoiceInput(string playerId, SearchSelector selector)
    {
        ImmutableArray<ActionInputOption> options =
        [
            .. StableSort.ByOrdinal(
                    Players[playerId].Zones.Library.Where(card => SearchSelectorMatches(card, selector)),
                    static card => card.Id)
                .Select(CardChoiceOption),
        ];
        return new ActionInput
        {
            Key = LibraryCardInput,
            Kind = "library_card",
            Required = false,
            Options = options,
            Visibility = InputVisibility.Controller,
        };
    }

    /// <summary>
    /// The caller's library card: absent or null to find nothing (rule 701.19b), otherwise a card in
    /// the player's library that matches the selector.
    /// </summary>
    private string? LibraryCardChoiceError(string playerId, SearchSelector selector, RulesMap args)
    {
        if (!args.Entries.TryGetValue(LibraryCardInput, out var choice) || choice is RulesNull)
        {
            return null;
        }

        if (choice is not RulesText { Value: var cardId })
        {
            return RulesErrorCodes.InvalidLibraryCardChoice;
        }

        return Players[playerId].Zones.Library.Any(card => string.Equals(card.Id, cardId, StringComparison.Ordinal) && SearchSelectorMatches(card, selector))
            ? null
            : RulesErrorCodes.InvalidLibraryCardChoice;
    }

    /// <summary>The activation's source zone: the battlefield unless <c>source_zone</c> names the hand; null for any other value.</summary>
    private static Zone? ActivationSourceZone(RulesMap args) =>
        !args.Entries.TryGetValue("source_zone", out var value) || value is RulesNull ? Zone.Battlefield
        : value is RulesText { Value: "battlefield" } ? Zone.Battlefield
        : value is RulesText { Value: "hand" } ? Zone.Hand
        : null;

    /// <summary>An ability activates only from its own zone, and from the hand only with a discard cost and no tap.</summary>
    private static string? ActivationZoneError(ActivatedAbility ability, Zone sourceZone) =>
        ability.Zone != sourceZone ? RulesErrorCodes.InvalidActivatedSourceZone
        : sourceZone == Zone.Hand && (ability.Cost.Tap || !ability.Cost.DiscardSelf) ? RulesErrorCodes.UnsupportedActivatedSourceCost
        : null;

    /// <summary>Checks the library-card and target inputs: each is required when the ability needs it and rejected otherwise.</summary>
    private string? ActivationInputError(string playerId, ActivatedAbility ability, RulesMap args)
    {
        var searchError = ActivationSearchEffect(ability) is { } search
            ? LibraryCardChoiceError(playerId, search.Selector, args)
            : args.Entries.ContainsKey(LibraryCardInput) ? RulesErrorCodes.UnexpectedActionArgs : null;
        if (searchError is not null)
        {
            return searchError;
        }

        switch (ActivationTargetRequirement(ability))
        {
            case null:
                return args.Entries.ContainsKey(TargetObjectInput) ? RulesErrorCodes.UnexpectedActionArgs : null;
            case { Type: TargetRequirementType.Unsupported }:
                return RulesErrorCodes.UnsupportedTargetRequirement;
            case var requirement:
                if (!args.Entries.TryGetValue(TargetObjectInput, out var value) || value is RulesNull)
                {
                    return RulesErrorCodes.TargetRequired;
                }

                return value is RulesText { Value: var targetId } &&
                       TargetOptions(playerId, requirement).Contains(new Target { Id = targetId, Type = TargetType.GameObject })
                    ? null
                    : RulesErrorCodes.IllegalTarget;
        }
    }

    /// <summary>Checks the tap, life, and mana costs in that order.</summary>
    private string? ActivationCostError(string playerId, GameObject card, ActivatedAbility ability) =>
        TapCostError(card, ability.Cost.Tap)
        ?? (ActivationLifeCost(playerId, ability) > Players[playerId].Life ? RulesErrorCodes.InsufficientLife : null)
        ?? (ability.Cost.Mana is { } mana && !ManaPayment.CanPay(mana, ManaPoolOf(playerId), null) ? RulesErrorCodes.InsufficientMana : null);

    /// <summary>The life an ability costs: its fixed amount, or the number of colors in the player's commanders' identities.</summary>
    private long ActivationLifeCost(string playerId, ActivatedAbility ability) =>
        ability.Cost.LifeFromCommanderColorIdentity ? CommanderColors(playerId).Length : PositiveOrZero(ability.Cost.Life);

    /// <summary>
    /// Pays the cost that moves or taps the source: a battlefield source taps or is sacrificed, and a
    /// hand source is discarded. Returns the zone the source ends in.
    /// </summary>
    private (GameState Game, Zone Zone) PayActivationSourceCost(string playerId, GameObject card, Zone sourceZone, ActivatedAbility ability, EventCause payment)
    {
        var player = Players[playerId];
        if (sourceZone == Zone.Hand || ability.Cost.SacrificeSelf)
        {
            var discarded = MoveToZone(card, Zone.Graveyard) with { Tapped = false };
            var zones = (sourceZone == Zone.Hand
                    ? player.Zones with { Hand = [.. player.Zones.Hand.Where(other => !string.Equals(other.Id, card.Id, StringComparison.Ordinal))] }
                    : player.Zones with { Battlefield = [.. player.Zones.Battlefield.Where(other => !string.Equals(other.Id, card.Id, StringComparison.Ordinal))] })
                with
            {
                Graveyard = player.Zones.Graveyard.Insert(0, discarded),
            };
            var reason = sourceZone == Zone.Hand ? ZoneChangeReason.Discarded : ZoneChangeReason.Sacrificed;
            return (WithPlayer(player with { Zones = zones }).RecordZoneChange(card, Zone.Graveyard, reason, payment), Zone.Graveyard);
        }

        return (UpdateBattlefieldObject(playerId, card.Id, current => current with { Tapped = current.Tapped || ability.Cost.Tap }), Zone.Battlefield);
    }

    /// <summary>
    /// The single-target requirement of an ability's effects: none when no effect targets, an
    /// artifact target, or an unsupported requirement for any other kind or for several kinds.
    /// </summary>
    private static TargetRequirement? ActivationTargetRequirement(ActivatedAbility ability)
    {
        ImmutableArray<string> kinds = [.. ability.Effects.Select(EffectTargetKind).OfType<string>().Distinct(StringComparer.Ordinal)];
        return kinds switch
        {
            [] => null,
            ["artifact"] => new TargetRequirement { Type = TargetRequirementType.Artifact },
            _ => new TargetRequirement { Type = TargetRequirementType.Unsupported },
        };
    }

    /// <summary>The target kind an effect names, if it targets.</summary>
    private static string? EffectTargetKind(CapabilityEffect effect) => effect switch
    {
        DrawCardsEffect draw => draw.Target,
        ExileGraveyardEffect exileGraveyard => exileGraveyard.Target,
        DamageEffect damage => damage.Target,
        UntapEffect untap => untap.Target,
        DestroyEffect destroy => destroy.Target,
        ExileEffect exile => exile.Target,
        CounterSpellEffect counter => counter.Target,
        _ => null,
    };

    private static SearchLibraryToBattlefieldEffect? ActivationSearchEffect(ActivatedAbility ability) =>
        ability.Effects.OfType<SearchLibraryToBattlefieldEffect>().FirstOrDefault();
}
