using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>Effect resolution, resolution-time target checks, and deferred effects.</summary>
public sealed partial record GameState
{
    private const string TargetPlayerIdInput = "target_player_id";
    private const string ScryBottomInput = "scry_bottom";

    /// <summary>
    /// Resolves a stack item already removed from the stack: applies or defers its effects, moves a
    /// spell's object to its destination, emits the resolution, applies the state-based actions its
    /// effects require, and puts enters-the-battlefield triggers on the stack.
    /// </summary>
    internal GameState ResolveStackItem(StackItem item)
    {
        var game = ApplyStackItemEffects(item);
        var resolution = EventCause.ForStackItem(item, null);
        if (item.Type != StackItemType.Spell)
        {
            return game.AppendEvent(
                    GameEventTypes.StackItemResolved,
                    item.ControllerId,
                    item.SourceObjectId,
                    null,
                    RulesValue.Map(
                    [
                        ("card_id", item.Payload.CardId),
                        ("resolution", CanonicalNames.Of(item.Type)),
                        ("stack_item_id", item.Id),
                    ]),
                    resolution)
                .ApplyResolutionStateBasedActions(item);
        }

        if (item.Card is not { } card || item.OwnerId is null || !game.Players.TryGetValue(item.OwnerId, out var owner))
        {
            return game.AppendEvent(
                    GameEventTypes.StackItemResolved,
                    item.ControllerId,
                    item.SourceObjectId,
                    null,
                    RulesValue.Map([("resolution", "owner_missing"), ("stack_item_id", item.Id)]),
                    resolution)
                .ApplyResolutionStateBasedActions(item);
        }

        (game, var destination) = game.ResolutionDestination(item, card);
        owner = game.Players[owner.Id];
        GameObject resolved;
        PlayerZones zones;
        if (destination.Zone == Zone.Battlefield)
        {
            resolved = game.EnterBattlefield(card, owner) with { AttachedToId = destination.AttachedToId };
            zones = owner.Zones with { Battlefield = owner.Zones.Battlefield.Insert(0, resolved) };
        }
        else
        {
            resolved = MoveToZone(card, Zone.Graveyard);
            zones = owner.Zones with { Graveyard = owner.Zones.Graveyard.Insert(0, resolved) };
        }

        game = game.WithPlayer(owner with { Zones = zones }).RecordZoneChange(card, destination.Zone, ZoneChangeReason.Resolved, resolution);
        if (destination.AttachedToId is { } hostId)
        {
            game = game.AppendEvent(
                GameEventTypes.CapabilityEffectApplied,
                item.ControllerId,
                item.SourceObjectId,
                null,
                RulesValue.Map([("effect", "attachment"), ("target_id", hostId), ("target_type", "object"), ("stack_item_id", item.Id)]),
                EventCause.ForStackItem(item, "attachment"));
        }

        var details = RulesValue.Map(destination.Details.Entries.SetItems(
        [
            KeyValuePair.Create("card_id", (RulesValue)card.CardId),
            KeyValuePair.Create("stack_item_id", (RulesValue)item.Id),
        ]));
        game = game.AppendEvent(GameEventTypes.StackItemResolved, item.ControllerId, item.SourceObjectId, destination.Zone, details, resolution)
            .ApplyResolutionStateBasedActions(item);
        return destination.Zone == Zone.Battlefield ? game.PutEntersBattlefieldTriggersOnStack(resolved, resolution) : game;
    }

    /// <summary>
    /// Records the resolution choice a priority pass carries (a target player or a scry decision) on
    /// the top stack item. Arguments are rejected when the top item asks for no choice. Called only
    /// with a non-empty stack; an empty-stack pass rejects arguments before reaching it.
    /// </summary>
    internal RulesResult<GameState> BindPriorityPassInputs(string playerId, RulesMap args)
    {
        switch (PassChoiceOf(playerId))
        {
            case PassChoice.TargetPlayer:
                if (args.Entries.Keys.Any(static key => key != TargetPlayerIdInput))
                {
                    return RulesResult.Failure<GameState>(RulesErrorCodes.UnexpectedActionArgs);
                }

                if (!args.Entries.TryGetValue(TargetPlayerIdInput, out var chosen) || chosen is RulesNull)
                {
                    return RulesResult.Failure<GameState>(RulesErrorCodes.TargetPlayerRequired);
                }

                return chosen is RulesText { Value: var targetPlayerId } &&
                       TargetPlayerChoices().Any(player => string.Equals(player.Id, targetPlayerId, StringComparison.Ordinal))
                    ? RulesResult.Success(WithTopStackPayload(payload => payload with { TargetPlayerId = targetPlayerId }))
                    : RulesResult.Failure<GameState>(RulesErrorCodes.InvalidTargetPlayer);

            case PassChoice.Scry:
                if (args.Entries.Keys.Any(static key => key != ScryBottomInput))
                {
                    return RulesResult.Failure<GameState>(RulesErrorCodes.UnexpectedActionArgs);
                }

                var bottom = args.Entries.TryGetValue(ScryBottomInput, out var value) ? value : RulesValue.FromBoolean(false);
                return bottom is RulesBoolean { Value: var scryBottom }
                    ? RulesResult.Success(WithTopStackPayload(payload => payload with { ScryBottom = scryBottom }))
                    : RulesResult.Failure<GameState>(RulesErrorCodes.InvalidScryChoice);

            default:
                return args.Entries.IsEmpty ? RulesResult.Success(this) : RulesResult.Failure<GameState>(RulesErrorCodes.UnexpectedActionArgs);
        }
    }

    /// <summary>The resolution choice a pass by <paramref name="playerId"/> carries for the top stack item.</summary>
    internal PassChoice PassChoiceOf(string playerId)
    {
        if (Stack.IsEmpty || !string.Equals(Stack[0].ControllerId, playerId, StringComparison.Ordinal))
        {
            return PassChoice.None;
        }

        var top = Stack[0];
        if (top.Type == StackItemType.TriggeredAbility &&
            top.Payload.Effects.Any(static effect => effect is ExileGraveyardEffect { Target: TargetPlayer }))
        {
            return PassChoice.TargetPlayer;
        }

        return top.Type is StackItemType.TriggeredAbility or StackItemType.ActivatedAbility &&
               top.Payload.Effects.Any(static effect => effect is ScryEffect { Amount: 1 }) &&
               ScryTopCard(playerId) is not null
            ? PassChoice.Scry
            : PassChoice.None;
    }

    /// <summary>The players a target-player choice may name: every living player, in turn order.</summary>
    internal ImmutableArray<PlayerState> TargetPlayerChoices() =>
        [.. TurnOrder.Where(IsLivePlayer).Select(playerId => Players[playerId])];

    /// <summary>The top card of the player's library, which a scry looks at; null when the library is empty.</summary>
    internal GameObject? ScryTopCard(string playerId) =>
        Players.TryGetValue(playerId, out var player) && !player.Zones.Library.IsEmpty ? player.Zones.Library[0] : null;

    /// <summary>The snake_case kind of an effect, as events name it.</summary>
    internal static string EffectName(CapabilityEffect effect) => effect switch
    {
        CreatureCharacteristicsEffect => "creature_characteristics",
        EntersTappedEffect => "enters_tapped",
        EntersTappedUnlessControllerControlsLandSubtypeEffect => "enters_tapped_unless_controller_controls_land_subtype",
        EntersTappedUnlessControllerControlsBasicLandsEffect => "enters_tapped_unless_controller_controls_basic_lands",
        EntersTappedUnlessControllerControlsOtherLandsEffect => "enters_tapped_unless_controller_controls_other_lands",
        EntersTappedUnlessOpponentsControlLandsEffect => "enters_tapped_unless_opponents_control_lands",
        EntersTappedUnlessPaysLifeEffect => "enters_tapped_unless_pays_life",
        EntersTappedUnlessRevealsLandSubtypeEffect => "enters_tapped_unless_reveals_land_subtype",
        NoMaximumHandSizeEffect => MetadataOnlyRecords.NoMaximumHandSize,
        IndestructibleEffect => "indestructible",
        CostReductionEffect => "cost_reduction",
        SearchLibraryToBattlefieldEffect => "search_library_to_battlefield",
        StaticUntapEffect => "static_untap",
        PowerToughnessModifierEffect or KeywordModifierEffect => "continuous_modifier",
        AttachmentEffect => "attachment",
        DrawCardsEffect => "draw_cards",
        ScryEffect => "scry",
        ExileGraveyardEffect => "exile_graveyard",
        LoseLifeEffect => "lose_life",
        DamageEffect => "damage",
        UntapEffect => "untap",
        DynamicDamageEffect => "dynamic_damage",
        DestroyEffect => "destroy",
        ExileEffect => "exile",
        DestroyAllCreaturesEffect => "destroy_all_creatures",
        CounterSpellEffect => "counter_spell",
        _ => throw new ArgumentOutOfRangeException(nameof(effect), effect, "The effect has no name."),
    };

    /// <summary>
    /// Applies a stack item's effects in order. When an effect's target is no longer legal, or a
    /// destroy or exile effect would move a commander, the item applies none of its effects and one
    /// deferral is recorded instead. Countering a commander spell defers only the counter effect
    /// (<see cref="ApplyCounterSpell"/>).
    /// </summary>
    private GameState ApplyStackItemEffects(StackItem item)
    {
        foreach (var effect in item.Payload.Effects)
        {
            if (TargetResolutionFailure(item, effect) is { } failure)
            {
                return Deferred(item, EffectName(effect), failure.Reason, failure.Details);
            }
        }

        return item.Payload.Effects.Aggregate(this, (game, effect) => game.ApplyStackEffect(item, effect));
    }

    /// <summary>
    /// Why a targeted effect cannot resolve: its target is gone or no longer matches, or a destroy or
    /// exile effect would move a commander, which needs a zone replacement the engine does not model.
    /// Null when the target is still legal or the effect has none.
    /// </summary>
    private (string Reason, RulesMap Details)? TargetResolutionFailure(StackItem item, CapabilityEffect effect)
    {
        var missing = (DeferredEffectReasons.TargetMissing, RulesValue.EmptyMap);
        switch (effect)
        {
            case DestroyEffect { Target: TargetCreature or TargetArtifactEnchantmentOrPlaneswalker } destroy:
                return SelectedTargetId(item, TargetType.GameObject) is { } destroyId &&
                       FindBattlefieldObject(destroyId) is { } destroyed && MatchesDestroyTarget(destroyed, destroy.Target)
                    ? CommanderReplacement(destroyed.CommanderDesignationId, destroyId)
                    : missing;
            case ExileEffect { Target: TargetCreature or TargetNonlandPermanent } exile:
                return SelectedTargetId(item, TargetType.GameObject) is { } exileId &&
                       FindBattlefieldObject(exileId) is { } exiled && MatchesExileTarget(exiled, exile.Target)
                    ? CommanderReplacement(exiled.CommanderDesignationId, exileId)
                    : missing;
            case DamageEffect { Target: TargetAny }:
                return SelectedTarget(item) switch
                {
                    { Type: TargetType.Player, Id: var playerId } when IsLivePlayer(playerId) => null,
                    { Type: TargetType.GameObject, Id: var objectId } when IsLiveCreature(objectId) => null,
                    _ => missing,
                };
            case DrawCardsEffect { Recipient: TargetPlayerRecipient, Target: TargetOpponentPlayer }:
                return SelectedTargetId(item, TargetType.Player) is { } opponentId &&
                       !string.Equals(opponentId, item.ControllerId, StringComparison.Ordinal) && IsLivePlayer(opponentId)
                    ? null
                    : missing;
            case DrawCardsEffect { Recipient: TargetPlayerRecipient, Target: TargetPlayer }:
                return SelectedTargetId(item, TargetType.Player) is { } drawerId && IsLivePlayer(drawerId) ? null : missing;
            case CounterSpellEffect { Target: TargetSpell }:
                return SelectedTargetId(item, TargetType.StackItem) is { } spellId && FindStackSpell(spellId) is not null ? null : missing;
            case UntapEffect { Target: TargetArtifact }:
                return SelectedTargetId(item, TargetType.GameObject) is { } untapId &&
                       FindBattlefieldObject(untapId) is { } untapped && IsArtifact(untapped)
                    ? null
                    : missing;
            default:
                return null;
        }
    }

    /// <summary>
    /// A commander-replacement deferral when the target is a commander, which would need the
    /// command-zone replacement the engine does not model; otherwise null.
    /// </summary>
    private static (string Reason, RulesMap Details)? CommanderReplacement(string? designationId, string targetId) =>
        designationId is null
            ? null
            : (DeferredEffectReasons.CommanderReplacementRequired,
                RulesValue.Map([("commander_designation_id", designationId), ("target_id", targetId)]));

    /// <summary>
    /// Where a resolving spell's object goes. A permanent spell enters the battlefield; an Aura-style
    /// attachment enters attached to its still-legal target, or goes to the graveyard with a
    /// deferral when the target is gone. Other spells go to the graveyard.
    /// </summary>
    private (GameState Game, Destination Destination) ResolutionDestination(StackItem item, GameObject card)
    {
        if (!ResolvesToBattlefield(item, card))
        {
            return (this, new Destination(Zone.Graveyard, null, RulesValue.EmptyMap));
        }

        if (!item.Payload.Effects.Any(static effect => effect is AttachmentEffect { Target: TargetCreature }))
        {
            return (this, new Destination(Zone.Battlefield, null, RulesValue.EmptyMap));
        }

        if (SelectedTargetId(item, TargetType.GameObject) is { } hostId &&
            FindBattlefieldObject(hostId) is { } host &&
            AttachmentHostError(card, host) is null)
        {
            return (this, new Destination(Zone.Battlefield, hostId, OneEntryMap("attached_to_id", hostId)));
        }

        return (Deferred(item, "attachment", DeferredEffectReasons.TargetMissing, RulesValue.EmptyMap),
            new Destination(Zone.Graveyard, null, OneEntryMap("resolution", DeferredEffectReasons.TargetMissing)));
    }

    /// <summary>Where a resolving spell's object goes, the host an Aura enters attached to, and extra event details.</summary>
    private sealed record Destination(Zone Zone, string? AttachedToId, RulesMap Details);

    /// <summary>True when the spell is a permanent spell: its object or its capability has permanent card types.</summary>
    private static bool ResolvesToBattlefield(StackItem item, GameObject card) =>
        IsNonlandPermanentCard(card) || (item.Payload.Capability is { } capability && IsPermanentCapability(capability));

    private static bool IsPermanentCapability(CardCapability capability)
    {
        if (!capability.CardTypes.IsDefaultOrEmpty)
        {
            return !capability.CardTypes.Any(static type => type is "Instant" or "Sorcery" or LandType);
        }

        if (!capability.Abilities.IsDefaultOrEmpty && capability.Effects.IsDefaultOrEmpty)
        {
            return capability.Name is "Sol Ring" or "Arcane Signet";
        }

        return !capability.Effects.IsDefaultOrEmpty && capability.Effects.OfType<CreatureCharacteristicsEffect>().Any();
    }

    /// <summary>
    /// Applies the state-based actions a resolved item's effects call for (damage, destruction,
    /// exile, life loss, or an attachment). A commander that dies goes to its owner's graveyard and
    /// leaves its owner a pending command-zone choice, as after any other action.
    /// </summary>
    private GameState ApplyResolutionStateBasedActions(StackItem item) =>
        item.Payload.Effects.Any(RequiresStateBasedActions) ? CheckStateBasedActions() : this;

    private static bool RequiresStateBasedActions(CapabilityEffect effect) => effect is
        AttachmentEffect or DamageEffect or DestroyEffect or DestroyAllCreaturesEffect or DynamicDamageEffect or ExileEffect or LoseLifeEffect;

    /// <summary>Records that an effect was deferred, with its reason and any extra details; the item and effect are its cause.</summary>
    private GameState Deferred(StackItem item, string effect, string reason, RulesMap details) =>
        AppendEvent(
            GameEventTypes.CapabilityEffectDeferred,
            item.ControllerId,
            item.SourceObjectId,
            null,
            RulesValue.Map(details.Entries.SetItems(
            [
                KeyValuePair.Create("effect", (RulesValue)effect),
                KeyValuePair.Create("reason", (RulesValue)reason),
                KeyValuePair.Create("stack_item_id", (RulesValue)item.Id),
            ])),
            EventCause.ForStackItem(item, effect));

    private GameState Applied(StackItem item, string? playerId, RulesMap details, EventCause cause) =>
        AppendEvent(
            GameEventTypes.CapabilityEffectApplied,
            playerId,
            item.SourceObjectId,
            null,
            RulesValue.Map(details.Entries.SetItem("stack_item_id", item.Id)),
            cause);

    /// <summary>Returns this state with the top stack item's payload replaced.</summary>
    private GameState WithTopStackPayload(Func<StackPayload, StackPayload> update) =>
        this with { Stack = Stack.SetItem(0, Stack[0] with { Payload = update(Stack[0].Payload) }) };
}

/// <summary>The resolution choice a priority pass may carry for the top stack item.</summary>
internal enum PassChoice
{
    None,
    TargetPlayer,
    Scry,
}
