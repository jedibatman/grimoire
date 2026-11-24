using System.Collections.Immutable;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using static Grimoire.GameRules.Capabilities.CapabilitySchemaErrorCodes;
using static Grimoire.GameRules.Tests.Capabilities.CapabilityTestSupport;

namespace Grimoire.GameRules.Tests.Capabilities;

/// <summary>
/// Semantic schema validation of supported capabilities, and the downgrade a bundle applies to a
/// supported capability that fails it. Shapes the closed records cannot express (unknown kinds,
/// extra or missing fields) have no case here.
/// </summary>
public sealed class CapabilitySchemaTests
{
    [Fact]
    public void ValidatesCurrentlyExecutableAbilityAndEffectShapes()
    {
        var capability = Supported(
            "valid",
            [
                TapFor(ChoiceOf("W", "U")),
                TapFor(Mana("opponent_land_choice")),
                new ManaAbility(
                    new ManaAbilityCost(true, Generic(1), 1),
                    [new ManaProduction("C", 1, null, new ManaRestriction("cast_card_type", ["Artifact"]))],
                    null,
                    []),
                new ManaAbility(new ManaAbilityCost(true, null, null), [ChoiceOf("B", "G")], null, [new DamageEffect(1, null, "controller")]),
                new KeywordAbility("flying"),
                new TriggeredAbility("enters_battlefield", "self", new DrawCardsEffect(1, false, "controller", null)),
                new ActivatedAbility(
                    new ActivationCost(false, false, true, Generic(2), null, false),
                    [new DrawCardsEffect(1, false, "controller", null)],
                    Zone.Hand),
            ],
            [
                new CreatureCharacteristicsEffect("2", "2"),
                new EntersTappedEffect(),
                new PowerToughnessModifierEffect("attached_host", "static", 1, 1),
                new KeywordModifierEffect("attached_host", "static", ["flying", "vigilance"]),
                new AttachmentEffect("creature"),
                new DrawCardsEffect(2, false, "controller", null),
                new DamageEffect(3, "any_target", null),
                new DynamicDamageEffect("creatures_on_battlefield", "all_creatures"),
                new DestroyEffect("creature"),
                new DestroyAllCreaturesEffect("unenchanted_creatures", null, "prevented"),
                new CounterSpellEffect("spell"),
                new NoMaximumHandSizeEffect(),
                new IndestructibleEffect(),
                ForestSearch(),
                new CostReductionEffect("controller_artifact_spells", 1),
            ]);

        Assert.Empty(Errors(capability));
    }

    [Fact]
    public void ValidatesCostReductionEffectsAsClosedExecutableShapes()
    {
        var invalid = Supported(
            "invalid-cost-reducer",
            effects:
            [
                new CostReductionEffect("controller_spells", 1),
                new CostReductionEffect("controller_artifact_spells", 0),
            ]);

        AssertErrors(
            invalid,
            ("effects", 0, UnsupportedCostReductionScope),
            ("effects", 1, InvalidCostReductionAmount));
    }

    [Fact]
    public void ValidatesTopLevelLibrarySearchEffectsAsClosedForestSearchSpellShapes()
    {
        var invalid = Supported(
            "invalid-forest-search",
            effects:
            [
                new SearchLibraryToBattlefieldEffect(new SearchSelector("basic_land", []), false, true, null),
                new SearchLibraryToBattlefieldEffect(new SearchSelector("land_subtype", ["Forest"]), true, true, null),
                new SearchLibraryToBattlefieldEffect(new SearchSelector("land_subtype", ["Forest"]), false, false, null),
                new SearchLibraryToBattlefieldEffect(new SearchSelector("land_subtype", ["Plains", "Island"]), false, true, null),
                new SearchLibraryToBattlefieldEffect(new SearchSelector("land_subtype", ["Forest"]), false, true, new LandCountCondition(4)),
            ]);

        AssertErrors(invalid, [.. Enumerable.Range(0, 5).Select(static index => ("effects", index, UnsupportedSearchLibraryToBattlefieldShape))]);
    }

    [Fact]
    public void ValidatesStaticArtifactUntapEffectsAsClosedExecutableShapes()
    {
        var invalid = Supported(
            "invalid-static-untap",
            effects:
            [
                new StaticUntapEffect("controller_permanents", "each_other_player_untap_step"),
                new StaticUntapEffect("controller_artifacts", "controller_untap_step"),
            ]);

        AssertErrors(
            invalid,
            ("effects", 0, UnsupportedStaticUntapScope),
            ("effects", 1, UnsupportedStaticUntapTiming));
    }

    [Fact]
    public void ValidatesNoMaximumHandSizeEffectsAsClosedExecutableShapes()
    {
        // The effect carries no fields, so its only shape is the valid one.
        Assert.Empty(Errors(Supported("hand-size", effects: [new NoMaximumHandSizeEffect()])));
    }

    [Fact]
    public void ValidatesDynamicDamageEffectsAsClosedExecutableShapes()
    {
        var invalid = Supported(
            "invalid-dynamic-damage",
            effects:
            [
                new DynamicDamageEffect("3", "all_creatures"),
                new DynamicDamageEffect("creatures_on_battlefield", "target_creature"),
            ]);

        AssertErrors(
            invalid,
            ("effects", 0, InvalidDynamicDamageAmount),
            ("effects", 1, InvalidDynamicDamageScope));
    }

    [Fact]
    public void ValidatesSelfEnterDrawTriggeredAbilitiesAsClosedExecutableShapes()
    {
        var draw = new DrawCardsEffect(1, false, "controller", null);
        var invalid = Supported(
            "invalid-trigger",
            [
                new TriggeredAbility("dies", "self", draw),
                new TriggeredAbility("enters_battlefield", "another_permanent", draw),
                new TriggeredAbility("enters_battlefield", "self", new DamageEffect(1, "any_target", null)),
            ]);

        AssertErrors(
            invalid,
            ("abilities", 0, UnsupportedTriggerEvent),
            ("abilities", 1, UnsupportedTriggerSource),
            ("abilities", 2, UnsupportedTriggerEffect));
    }

    [Fact]
    public void ValidatesScryEffectsAsClosedScryOneShapes()
    {
        var invalid = Supported(
            "invalid-scry",
            [
                new TriggeredAbility("enters_battlefield", "self", new ScryEffect(2)),
                Activated(new ActivationCost(true, false, false, Generic(4), null, false), new ScryEffect(2)),
                Activated(new ActivationCost(true, false, false, null, null, false), new ScryEffect(1)),
            ],
            [new ScryEffect(2)]);

        AssertErrors(
            invalid,
            ("abilities", 0, UnsupportedTriggerEffect),
            ("abilities", 1, InvalidActivatedAbilityEffect),
            ("abilities", 2, InvalidActivatedAbilityCost),
            ("effects", 0, UnsupportedScryAmount));
    }

    [Fact]
    public void ValidatesGraveyardExileEffectsAsClosedTargetPlayerShapes()
    {
        var invalid = Supported(
            "invalid-graveyard-exile",
            [new TriggeredAbility("enters_battlefield", "self", new ExileGraveyardEffect("opponent"))],
            [new ExileGraveyardEffect("opponent")]);

        AssertErrors(
            invalid,
            ("abilities", 0, UnsupportedTriggerEffect),
            ("effects", 0, UnsupportedExileGraveyardTarget));
    }

    [Fact]
    public void ValidatesCombatKeywordAbilitiesAsClosedExecutableShapes()
    {
        AssertErrors(Supported("invalid-keyword", [new KeywordAbility("haste")]), ("abilities", 0, UnsupportedKeywordAbility));
    }

    [Fact]
    public void FromCapabilitiesDowngradesInvalidSupportedAbilityAndEffectShapes()
    {
        var invalid = Supported(
            "invalid",
            [new ManaAbility(new ManaAbilityCost(true, null, null), [], null, [])],
            [new DamageEffect(3, null, null)]);

        AssertErrors(
            invalid,
            ("abilities", 0, InvalidManaProduction),
            ("effects", 0, UnsupportedDamageShape));
        AssertDowngraded(invalid);
    }

    [Fact]
    public void ValidatesMinimalContinuousModifiersAsClosedExecutableShapes()
    {
        var invalid = Supported(
            "invalid-modifier",
            effects:
            [
                new PowerToughnessModifierEffect("attached_host", "until_end_of_turn", 1, 1),
                new PowerToughnessModifierEffect("creatures_you_control", "static", 1, 1),
                new PowerToughnessModifierEffect("attached_host", "static", 0, 0),
                new KeywordModifierEffect("attached_host", "static", ["haste"]),
                new KeywordModifierEffect("attached_host", "static", []),
            ]);

        AssertErrors(
            invalid,
            ("effects", 0, UnsupportedContinuousModifierDuration),
            ("effects", 1, UnsupportedContinuousModifierApplication),
            ("effects", 2, EmptyContinuousModifier),
            ("effects", 3, UnsupportedContinuousModifierKeyword),
            ("effects", 4, EmptyContinuousModifier));
    }

    [Fact]
    public void FromCapabilitiesDowngradesInvalidAttachmentAndModifierRecords()
    {
        var invalid = Supported("invalid-attachment", effects: [new AttachmentEffect("permanent")]);

        AssertErrors(invalid, ("effects", 0, UnsupportedAttachmentTarget));
        AssertDowngraded(invalid);
    }

    [Fact]
    public void ValidatesSupportedManaAbilitiesAsClosedExecutableShapes()
    {
        var tap = new ManaAbilityCost(true, null, null);
        var invalid = Supported(
            "invalid-mana",
            [
                new ManaAbility(new ManaAbilityCost(false, null, null), [Mana("C")], null, []),
                TapFor(new ManaProduction("C", 1, null, new ManaRestriction("cast_card_type", []))),
                TapFor(ChoiceOf("W", "W")),
                TapFor(ChoiceOf("W", "C")),
                TapFor(Mana("commander_identity_choice"), ChoiceOf("W", "U")),
                new ManaAbility(tap, [ChoiceOf("B", "G")], null, [new DamageEffect(1, null, "opponent")]),
                new ManaAbility(tap, [ChoiceOf("B", "G")], null, [new DamageEffect(2, null, "controller")]),
                new ManaAbility(tap, [ChoiceOf("B", "G")], null, [new LoseLifeEffect(1, "controller")]),
                new ManaAbility(tap, [Mana("C", 2)], new LandCountCondition(0), []),
                TapFor(new ManaProduction("opponent_land_choice", 1, ["W"], null)),
                TapFor(Mana("unknown_dynamic_choice")),
                TapFor(Mana("opponent_land_choice"), ChoiceOf("W", "U")),
            ]);

        AssertErrors(
            invalid,
            ("abilities", 0, InvalidManaCost),
            ("abilities", 1, InvalidManaProduction),
            ("abilities", 2, InvalidManaProduction),
            ("abilities", 3, InvalidManaProduction),
            ("abilities", 4, UnsupportedManaChoiceShape),
            ("abilities", 5, InvalidManaAbilityEffect),
            ("abilities", 6, InvalidManaAbilityEffect),
            ("abilities", 7, InvalidManaAbilityEffect),
            ("abilities", 8, InvalidManaAbilityCondition),
            ("abilities", 9, InvalidManaProduction),
            ("abilities", 10, InvalidManaProduction),
            ("abilities", 11, UnsupportedManaChoiceShape));
    }

    [Fact]
    public void ValidatesSupportedActivatedAbilitiesAsClosedExecutableShapes()
    {
        var draw = new DrawCardsEffect(1, false, "controller", null);
        var commanderLife = Supported(
            "commander-life-draw",
            [Activated(new ActivationCost(true, false, false, Generic(3), null, true), draw)]);
        Assert.Empty(Errors(commanderLife));

        var sacrifice = new ActivationCost(true, true, false, null, null, false);
        var basicSearch = new SearchSelector("basic_land", []);
        var invalid = Supported(
            "invalid-activated",
            [
                Activated(new ActivationCost(true, false, false, null, null, false), new SearchLibraryToBattlefieldEffect(basicSearch, true, true, null)),
                Activated(sacrifice, new SearchLibraryToBattlefieldEffect(new SearchSelector("land_subtype", ["Swamp", "Forest"]), true, true, null)),
                Activated(sacrifice, new SearchLibraryToBattlefieldEffect(new SearchSelector("land_subtype", ["Island"]), true, true, null)),
                Activated(sacrifice, new SearchLibraryToBattlefieldEffect(basicSearch, true, false, null)),
                Activated(sacrifice, new SearchLibraryToBattlefieldEffect(basicSearch, true, true, new LandCountCondition(0))),
                new ActivatedAbility(new ActivationCost(false, false, true, Generic(2), null, false), [draw], Zone.Graveyard),
                new ActivatedAbility(new ActivationCost(true, false, true, Generic(2), null, false), [draw], Zone.Hand),
                new ActivatedAbility(new ActivationCost(false, false, false, Generic(2), null, false), [draw], Zone.Hand),
                Activated(new ActivationCost(false, false, true, Generic(2), null, false), draw),
                new ActivatedAbility(new ActivationCost(false, false, true, null, null, false), [draw], Zone.Hand),
                new ActivatedAbility(new ActivationCost(false, false, true, new Cost { Blue = 1 }, null, false), [draw], Zone.Hand),
            ]);

        AssertErrors(
            invalid,
            ("abilities", 0, InvalidActivatedAbilityCost),
            ("abilities", 1, InvalidActivatedAbilityEffect),
            ("abilities", 2, InvalidActivatedAbilityEffect),
            ("abilities", 3, InvalidActivatedAbilityEffect),
            ("abilities", 4, InvalidActivatedAbilityEffect),
            ("abilities", 5, InvalidActivatedZone),
            ("abilities", 6, InvalidActivatedAbilityCost),
            ("abilities", 7, InvalidActivatedAbilityCost),
            ("abilities", 8, InvalidActivatedAbilityCost),
            ("abilities", 9, InvalidActivatedAbilityCost),
            ("abilities", 10, InvalidActivatedAbilityCost));
    }

    [Fact]
    public void ValidatesUntapEffectsAsArtifactTargetOnlyShapes()
    {
        var cost = new ActivationCost(true, false, false, Generic(1), null, false);
        var valid = Supported("valid-untap", [Activated(cost, new UntapEffect("artifact"))], [new UntapEffect("artifact")]);
        Assert.Empty(Errors(valid));

        var invalid = Supported("invalid-untap", [Activated(cost, new UntapEffect("creature"))], [new UntapEffect("creature")]);

        AssertErrors(
            invalid,
            ("abilities", 0, InvalidActivatedAbilityEffect),
            ("effects", 0, InvalidUntapTarget));
    }

    [Fact]
    public void ValidatesSupportedEffectsAsClosedExecutableShapes()
    {
        var invalid = Supported("invalid-effects", effects: [new CreatureCharacteristicsEffect("*", "2")]);

        AssertErrors(invalid, ("effects", 0, InvalidCreatureCharacteristics));
    }

    [Fact]
    public void ValidatesTargetOpponentDrawEffectsAsClosedExecutableShapes()
    {
        var valid = Supported(
            "target-opponent-draw",
            effects:
            [
                new DrawCardsEffect(3, false, "controller", null),
                new DrawCardsEffect(3, false, "target_player", "opponent_player"),
            ]);
        var validX = Supported("target-player-x-draw", effects: [new DrawCardsEffect(0, true, "target_player", "player")]);
        Assert.Empty(Errors(valid));
        Assert.Empty(Errors(validX));

        var invalid = Supported(
            "invalid-target-draw",
            effects:
            [
                new DrawCardsEffect(3, false, "target_player", null),
                new DrawCardsEffect(3, false, "target_player", "player"),
                new DrawCardsEffect(0, true, "target_player", "opponent_player"),
                new DrawCardsEffect(3, false, "controller", "opponent_player"),
            ]);

        AssertErrors(
            invalid,
            ("effects", 0, InvalidDrawRecipient),
            ("effects", 1, InvalidDrawAmount),
            ("effects", 2, InvalidDrawAmount),
            ("effects", 3, InvalidDrawRecipient));
    }

    [Fact]
    public void RejectsXTargetPlayerDrawEffectsInsideAbilityContexts()
    {
        var xDraw = new DrawCardsEffect(0, true, "target_player", "player");
        var activated = Supported(
            "activated-x-draw",
            [Activated(new ActivationCost(false, false, false, new Cost { Generic = 1, Blue = 1 }, null, false), xDraw)]);
        var triggered = Supported("triggered-x-draw", [new TriggeredAbility("enters_battlefield", "self", xDraw)]);

        Assert.Equal([new CapabilitySchemaError("abilities", 0, InvalidActivatedAbilityEffect)], CapabilitySchema.Validate(activated));
        Assert.Equal([new CapabilitySchemaError("abilities", 0, UnsupportedTriggerEffect)], CapabilitySchema.Validate(triggered));
    }

    [Fact]
    public void ValidatesConditionalTappedEntryEffectsAsClosedExecutableShapes()
    {
        var valid = Supported(
            "check-land",
            effects:
            [
                new EntersTappedUnlessControllerControlsLandSubtypeEffect(["Plains", "Island"]),
                new EntersTappedUnlessControllerControlsBasicLandsEffect(2),
                new EntersTappedUnlessControllerControlsOtherLandsEffect(2),
                new EntersTappedUnlessOpponentsControlLandsEffect(8),
                new EntersTappedUnlessRevealsLandSubtypeEffect(["Plains", "Swamp"]),
            ]);
        Assert.Empty(Errors(valid));

        ImmutableArray<CapabilityEffect> effects =
        [
            new EntersTappedUnlessControllerControlsLandSubtypeEffect([]),
            new EntersTappedUnlessControllerControlsLandSubtypeEffect(["Plains", "Gate"]),
            new EntersTappedUnlessControllerControlsBasicLandsEffect(0),
            new EntersTappedUnlessControllerControlsBasicLandsEffect(1),
            new EntersTappedUnlessControllerControlsBasicLandsEffect(3),
            new EntersTappedUnlessControllerControlsOtherLandsEffect(0),
            new EntersTappedUnlessControllerControlsOtherLandsEffect(1),
            new EntersTappedUnlessControllerControlsOtherLandsEffect(3),
            new EntersTappedUnlessOpponentsControlLandsEffect(0),
            new EntersTappedUnlessOpponentsControlLandsEffect(7),
            new EntersTappedUnlessOpponentsControlLandsEffect(9),
            new EntersTappedUnlessRevealsLandSubtypeEffect([]),
            new EntersTappedUnlessRevealsLandSubtypeEffect(["Plains", "Gate"]),
        ];

        AssertErrors(
            Supported("invalid-check-land", effects: effects),
            [.. Enumerable.Range(0, effects.Length).Select(static index => ("effects", index, UnsupportedConditionalEntersTappedShape))]);
    }

    [Fact]
    public void ValidatesPayLifeTappedEntryEffectsAsClosedExecutableShapes()
    {
        Assert.Empty(Errors(Supported("shock-land", effects: [new EntersTappedUnlessPaysLifeEffect(2)])));

        var invalid = Supported(
            "invalid-shock-land",
            effects: [new EntersTappedUnlessPaysLifeEffect(1), new EntersTappedUnlessPaysLifeEffect(3)]);

        AssertErrors(
            invalid,
            ("effects", 0, UnsupportedConditionalEntersTappedShape),
            ("effects", 1, UnsupportedConditionalEntersTappedShape));
    }

    [Fact]
    public void RequiresRegenerationMarkerForUnenchantedCreatureSweepers()
    {
        var invalid = Supported("missing-regeneration-marker", effects: [new DestroyAllCreaturesEffect("unenchanted_creatures", null, null)]);

        Assert.Equal([new CapabilitySchemaError("effects", 0, InvalidDestroyAllCreaturesRegeneration)], CapabilitySchema.Validate(invalid));
    }

    [Fact]
    public void ValidatesTargetedDestroyTargetKindsAsClosedExecutableShapes()
    {
        Assert.Empty(Errors(Supported("fracture-like", effects: [new DestroyEffect("artifact_enchantment_or_planeswalker")])));

        var invalid = Supported("generic-permanent-removal", effects: [new DestroyEffect("permanent")]);
        Assert.Equal([new CapabilitySchemaError("effects", 0, InvalidDestroyTarget)], CapabilitySchema.Validate(invalid));
    }

    [Fact]
    public void ValidatesTargetedExileTargetKindsAndLifeGainRiderAsClosedExecutableShapes()
    {
        Assert.Empty(Errors(Supported("creature-exile", effects: [new ExileEffect("creature", null)])));
        Assert.Empty(Errors(Supported("swords-like", effects: [new ExileEffect("creature", "power")])));
        Assert.Empty(Errors(Supported("anguished-like", effects: [new ExileEffect("nonland_permanent", null)])));

        var invalid = Supported(
            "invalid-exile",
            effects:
            [
                new ExileEffect("permanent", null),
                new ExileEffect("creature", "toughness"),
                new ExileEffect("nonland_permanent", "power"),
            ]);

        AssertErrors(
            invalid,
            ("effects", 0, InvalidExileTarget),
            ("effects", 1, InvalidExileLifeGain),
            ("effects", 2, InvalidExileLifeGain));
    }

    [Fact]
    public void ValidatesControllerLifeLossEffectsAsClosedExecutableShapes()
    {
        Assert.Empty(Errors(Supported("life-loss", effects: [new LoseLifeEffect(2, "controller")])));

        var targeted = Supported("targeted-life-loss", effects: [new LoseLifeEffect(2, "target_player")]);
        Assert.Equal([new CapabilitySchemaError("effects", 0, InvalidLoseLifeRecipient)], CapabilitySchema.Validate(targeted));
    }

    [Fact]
    public void FromCapabilitiesDowngradesSupportedShapesTheEngineCannotExecute()
    {
        var invalid = Supported("partial", effects: [new DestroyEffect("permanent")]);

        Assert.Equal([InvalidDestroyTarget], Errors(invalid));
        AssertDowngraded(invalid);
    }

    [Fact]
    public void FromCapabilitiesLeavesUnsupportedRecordsVisibleWithoutSchemaValidation()
    {
        var unsupported = Supported("unsupported", effects: [new DestroyEffect("permanent")]) with
        {
            SupportStatus = SupportStatus.Unsupported,
            UnsupportedReasons = [NotAuthored],
        };

        var bundle = FromCapabilities(unsupported);
        var capability = bundle.CardsByOracleId["unsupported"];

        Assert.Equal(["unsupported"], bundle.UnsupportedCardIds);
        Assert.Equal(SupportStatus.Unsupported, capability.SupportStatus);
        Assert.Equal(Json(unsupported.Effects), Json(capability.Effects));
        Assert.Equal([NotAuthored], capability.UnsupportedReasons);
    }

    [Fact]
    public void RejectsOutOfRangeAmountsTargetsAndScopesWithOneCodeEach()
    {
        ImmutableArray<(CapabilityEffect Effect, string Code)> cases =
        [
            (new DamageEffect(0, "any_target", null), InvalidDamageAmount),
            (new DamageEffect(3, "creature", null), InvalidDamageTarget),
            (new LoseLifeEffect(0, "controller"), InvalidLoseLifeAmount),
            (new DrawCardsEffect(1, false, "target_player", "creature"), InvalidDrawTarget),
            (new CounterSpellEffect("creature_spell"), InvalidCounterSpellTarget),
            (new DestroyAllCreaturesEffect("nonland_creatures", null, null), InvalidDestroyAllCreaturesScope),
            (new DestroyAllCreaturesEffect("all_creatures", 0, null), InvalidDestroyAllCreaturesLifeGain),
            (new DestroyAllCreaturesEffect("all_creatures", 1, "prevented"), UnsupportedDestroyAllCreaturesShape),
        ];

        Assert.All(cases, static item => Assert.Equal([item.Code], Errors(Supported("out-of-range", effects: [item.Effect]))));
    }

    private static SearchLibraryToBattlefieldEffect ForestSearch() =>
        new(new SearchSelector("land_subtype", ["Forest"]), false, true, null);

    private static ActivatedAbility Activated(ActivationCost cost, CapabilityEffect effect) => new(cost, [effect], Zone.Battlefield);

    /// <summary>Asserts the capability fails the schema with at least each of <paramref name="expected"/>.</summary>
    private static void AssertErrors(CardCapability capability, params ImmutableArray<(string Field, int Index, string Code)> expected)
    {
        var errors = CapabilitySchema.Validate(capability);
        Assert.NotEmpty(errors);
        Assert.All(errors, static error => Assert.Contains(error.Code, CapabilitySchemaErrorCodes.All));
        foreach (var (field, index, code) in expected)
        {
            Assert.Contains(new CapabilitySchemaError(field, index, code), errors);
        }
    }

    /// <summary>Asserts a bundle downgrades the supported capability to unsupported with the schema reason.</summary>
    private static void AssertDowngraded(CardCapability invalid)
    {
        var bundle = FromCapabilities(invalid);
        var capability = bundle.CardsByOracleId[invalid.OracleCardId];

        Assert.Equal([invalid.OracleCardId], bundle.UnsupportedCardIds);
        Assert.Equal(SupportStatus.Unsupported, capability.SupportStatus);
        Assert.Empty(capability.Abilities);
        Assert.Empty(capability.Effects);
        Assert.Contains("invalid_capability_schema", capability.UnsupportedReasons);
    }
}
