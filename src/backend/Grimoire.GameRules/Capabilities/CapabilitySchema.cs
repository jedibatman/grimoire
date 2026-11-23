using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Engine;
using Codes = Grimoire.GameRules.Capabilities.CapabilitySchemaErrorCodes;

namespace Grimoire.GameRules.Capabilities;

/// <summary>
/// One semantic failure of a supported capability: the collection (<c>abilities</c> or
/// <c>effects</c>), the item's index in it, and a code from <see cref="CapabilitySchemaErrorCodes"/>.
/// </summary>
public sealed record CapabilitySchemaError(string Field, long Index, string Code);

/// <summary>
/// The semantic rules a supported capability must meet before the engine treats it as executable:
/// positive amounts, closed color codes, closed scopes and target kinds, and the ability contexts
/// each effect may appear in. The closed ability and effect records already rule out unknown kinds
/// and extra fields; unsupported capabilities pass unchanged so they stay visible.
/// </summary>
public static class CapabilitySchema
{
    private static readonly ImmutableArray<string> ManaColors = ["W", "U", "B", "R", "G", "C"];
    private static readonly ImmutableArray<string> ColoredManaColors = ["W", "U", "B", "R", "G"];
    private static readonly ImmutableArray<string> BasicLandSubtypes = ["Plains", "Island", "Swamp", "Mountain", "Forest"];
    private static readonly ImmutableArray<string> PlainsOrIsland = ["Plains", "Island"];

    /// <summary>The keywords the combat rules model.</summary>
    internal static readonly ImmutableArray<string> CombatKeywords = ["defender", "flying", "reach", "vigilance"];

    /// <summary>The semantic errors of <paramref name="capability"/>; empty when it is valid or unsupported.</summary>
    /// <exception cref="ArgumentException">An ability or effect slot is null.</exception>
    public static ImmutableArray<CapabilitySchemaError> Validate(CardCapability capability)
    {
        ArgumentNullException.ThrowIfNull(capability);
        if (capability.SupportStatus != SupportStatus.Supported)
        {
            return [];
        }

        var errors = ImmutableArray.CreateBuilder<CapabilitySchemaError>();
        var abilities = capability.Abilities.IsDefault ? [] : capability.Abilities;
        for (var index = 0; index < abilities.Length; index++)
        {
            if (AbilityError(abilities[index]) is { } code)
            {
                errors.Add(new CapabilitySchemaError("abilities", index, code));
            }
        }

        var effects = capability.Effects.IsDefault ? [] : capability.Effects;
        for (var index = 0; index < effects.Length; index++)
        {
            if (EffectError(effects[index]) is { } code)
            {
                errors.Add(new CapabilitySchemaError("effects", index, code));
            }
        }

        return errors.ToImmutable();
    }

    private static string? AbilityError(CapabilityAbility? ability) => ability switch
    {
        ManaAbility mana => ManaAbilityError(mana),
        ActivatedAbility activated => ActivatedAbilityError(activated),
        KeywordAbility keyword => CombatKeywords.Contains(keyword.Keyword) ? null : Codes.UnsupportedKeywordAbility,
        TriggeredAbility triggered => TriggeredAbilityError(triggered),
        _ => throw new ArgumentException("A capability ability slot is null.", nameof(ability)),
    };

    private static string? ManaAbilityError(ManaAbility ability)
    {
        if (ability.Cost is not { Tap: true } cost || !ValidManaCost(cost.Mana) || cost.Life is <= 0)
        {
            return Codes.InvalidManaCost;
        }

        var produces = OrEmpty(ability.Produces);
        if (produces.IsEmpty || !produces.All(ValidManaProduction))
        {
            return Codes.InvalidManaProduction;
        }

        if (ability.Condition is { MinLands: <= 0 })
        {
            return Codes.InvalidManaAbilityCondition;
        }

        if (produces.Count(static production => IsSelectable(production.Color)) > 1)
        {
            return Codes.UnsupportedManaChoiceShape;
        }

        return OrEmpty(ability.Effects).All(static effect => effect is DamageEffect { Amount: 1, Target: null, Recipient: "controller" })
            ? null
            : Codes.InvalidManaAbilityEffect;
    }

    private static string? ActivatedAbilityError(ActivatedAbility ability)
    {
        if (ability.Zone is not (Zone.Battlefield or Zone.Hand))
        {
            return Codes.InvalidActivatedZone;
        }

        if (!ValidActivationCost(ability.Cost) || !ValidActivationCostForZone(ability.Zone, ability.Cost))
        {
            return Codes.InvalidActivatedAbilityCost;
        }

        var effects = OrEmpty(ability.Effects);
        return !effects.IsEmpty && effects.All(ValidActivatedAbilityEffect) ? null : Codes.InvalidActivatedAbilityEffect;
    }

    private static string? TriggeredAbilityError(TriggeredAbility ability)
    {
        if (ability.Event != "enters_battlefield")
        {
            return Codes.UnsupportedTriggerEvent;
        }

        if (ability.Source != "self")
        {
            return Codes.UnsupportedTriggerSource;
        }

        return ability.Effect switch
        {
            DrawCardsEffect draw when ValidAbilityDraw(draw) => null,
            ScryEffect { Amount: 1 } => null,
            ExileGraveyardEffect { Target: "player" } => null,
            _ => Codes.UnsupportedTriggerEffect,
        };
    }

    private static string? EffectError(CapabilityEffect? effect) => effect switch
    {
        CreatureCharacteristicsEffect stats => IsIntegerStat(stats.Power) && IsIntegerStat(stats.Toughness)
            ? null
            : Codes.InvalidCreatureCharacteristics,
        EntersTappedEffect or NoMaximumHandSizeEffect or IndestructibleEffect => null,
        EntersTappedUnlessControllerControlsLandSubtypeEffect check => ConditionalEntry(IsBasicLandSubtypePair(check.LandSubtypes)),
        EntersTappedUnlessRevealsLandSubtypeEffect reveal => ConditionalEntry(IsBasicLandSubtypePair(reveal.LandSubtypes)),
        EntersTappedUnlessControllerControlsBasicLandsEffect basics => ConditionalEntry(basics.MinLands == 2),
        EntersTappedUnlessControllerControlsOtherLandsEffect others => ConditionalEntry(others.MinLands == 2),
        EntersTappedUnlessOpponentsControlLandsEffect opponents => ConditionalEntry(opponents.MinLands == 8),
        EntersTappedUnlessPaysLifeEffect life => ConditionalEntry(life.Life == 2),
        CostReductionEffect reduction => reduction.Scope is not ("controller_artifact_spells" or "controller_aura_spells")
            ? Codes.UnsupportedCostReductionScope
            : reduction.Generic > 0 ? null : Codes.InvalidCostReductionAmount,
        SearchLibraryToBattlefieldEffect search => IsForestSearchSpell(search) ? null : Codes.UnsupportedSearchLibraryToBattlefieldShape,
        StaticUntapEffect untap => untap.Scope != "controller_artifacts"
            ? Codes.UnsupportedStaticUntapScope
            : untap.Timing == "each_other_player_untap_step" ? null : Codes.UnsupportedStaticUntapTiming,
        PowerToughnessModifierEffect modifier => ModifierError(modifier.Duration, modifier.AppliesTo) ??
            (modifier.PowerDelta == 0 && modifier.ToughnessDelta == 0 ? Codes.EmptyContinuousModifier : null),
        KeywordModifierEffect modifier => ModifierError(modifier.Duration, modifier.AppliesTo) ?? KeywordModifierError(modifier),
        AttachmentEffect attachment => attachment.Target == "creature" ? null : Codes.UnsupportedAttachmentTarget,
        DrawCardsEffect draw => DrawError(draw),
        ScryEffect scry => scry.Amount == 1 ? null : Codes.UnsupportedScryAmount,
        ExileGraveyardEffect exile => exile.Target == "player" ? null : Codes.UnsupportedExileGraveyardTarget,
        LoseLifeEffect loss => loss.Amount <= 0
            ? Codes.InvalidLoseLifeAmount
            : loss.Recipient == "controller" ? null : Codes.InvalidLoseLifeRecipient,
        DamageEffect damage => DamageError(damage),
        UntapEffect untap => untap.Target == "artifact" ? null : Codes.InvalidUntapTarget,
        DynamicDamageEffect damage => damage.Amount != "creatures_on_battlefield"
            ? Codes.InvalidDynamicDamageAmount
            : damage.Scope == "all_creatures" ? null : Codes.InvalidDynamicDamageScope,
        DestroyEffect destroy => destroy.Target is "creature" or "artifact_enchantment_or_planeswalker" ? null : Codes.InvalidDestroyTarget,
        ExileEffect exile => ExileError(exile),
        DestroyAllCreaturesEffect sweeper => SweeperError(sweeper),
        CounterSpellEffect counter => counter.Target == "spell" ? null : Codes.InvalidCounterSpellTarget,
        _ => throw new ArgumentException("A capability effect slot is null.", nameof(effect)),
    };

    private static string? ConditionalEntry(bool valid) => valid ? null : Codes.UnsupportedConditionalEntersTappedShape;

    private static string? ModifierError(string duration, string appliesTo) =>
        duration != "static" ? Codes.UnsupportedContinuousModifierDuration
        : appliesTo != "attached_host" ? Codes.UnsupportedContinuousModifierApplication
        : null;

    private static string? KeywordModifierError(KeywordModifierEffect modifier)
    {
        var keywords = OrEmpty(modifier.AddKeywords);
        if (!keywords.All(CombatKeywords.Contains) || !IsDistinct(keywords))
        {
            return Codes.UnsupportedContinuousModifierKeyword;
        }

        return keywords.IsEmpty ? Codes.EmptyContinuousModifier : null;
    }

    private static string? DrawError(DrawCardsEffect draw)
    {
        if (draw.Target is null)
        {
            return !IsPositiveAmount(draw) ? Codes.InvalidDrawAmount
                : draw.Recipient != "controller" ? Codes.InvalidDrawRecipient
                : null;
        }

        return draw.Recipient != "target_player" ? Codes.InvalidDrawRecipient
            : draw.Target is not ("opponent_player" or "player") ? Codes.InvalidDrawTarget
            : draw.Target == "opponent_player" && !IsPositiveAmount(draw) ? Codes.InvalidDrawAmount
            : draw.Target == "player" && !IsX(draw) ? Codes.InvalidDrawAmount
            : null;
    }

    private static string? DamageError(DamageEffect damage) =>
        damage.Target is null || damage.Recipient is not null ? Codes.UnsupportedDamageShape
        : damage.Amount <= 0 ? Codes.InvalidDamageAmount
        : damage.Target == "any_target" ? null
        : Codes.InvalidDamageTarget;

    private static string? ExileError(ExileEffect exile) =>
        exile.Target is not ("creature" or "nonland_permanent") ? Codes.InvalidExileTarget
        : exile.TargetControllerGainsLife is null || (exile.TargetControllerGainsLife == "power" && exile.Target == "creature") ? null
        : Codes.InvalidExileLifeGain;

    private static string? SweeperError(DestroyAllCreaturesEffect sweeper)
    {
        if (sweeper.ControllerLifeGainPerDestroyed is not null && sweeper.Regeneration is not null)
        {
            return Codes.UnsupportedDestroyAllCreaturesShape;
        }

        if (sweeper.Scope is not ("all_creatures" or "unenchanted_creatures"))
        {
            return Codes.InvalidDestroyAllCreaturesScope;
        }

        if (sweeper.ControllerLifeGainPerDestroyed is <= 0)
        {
            return Codes.InvalidDestroyAllCreaturesLifeGain;
        }

        var regenerationValid = sweeper.Scope == "unenchanted_creatures"
            ? sweeper.Regeneration == "prevented"
            : sweeper.Regeneration is null or "prevented";
        return regenerationValid ? null : Codes.InvalidDestroyAllCreaturesRegeneration;
    }

    private static bool ValidActivatedAbilityEffect(CapabilityEffect effect) => effect switch
    {
        SearchLibraryToBattlefieldEffect search => ValidAbilitySearch(search),
        ScryEffect { Amount: 1 } => true,
        DrawCardsEffect draw => ValidAbilityDraw(draw),
        UntapEffect { Target: "artifact" } => true,
        _ => false,
    };

    private static bool ValidAbilitySearch(SearchLibraryToBattlefieldEffect search)
    {
        var selector = search.Selector switch
        {
            { Type: "basic_land" } basic => OrEmpty(basic.LandSubtypes).IsEmpty,
            { Type: "land_subtype" } subtype => OrEmpty(subtype.LandSubtypes).SequenceEqual(PlainsOrIsland),
            _ => false,
        };
        return selector && search.Shuffle && search.UntapIf is null or { MinLands: > 0 };
    }

    private static bool IsForestSearchSpell(SearchLibraryToBattlefieldEffect search) =>
        search is { Selector.Type: "land_subtype", EntersTapped: false, Shuffle: true, UntapIf: null } &&
        OrEmpty(search.Selector.LandSubtypes) is ["Forest"];

    private static bool ValidAbilityDraw(DrawCardsEffect draw) =>
        draw is { Recipient: "controller", Target: null } && IsPositiveAmount(draw);

    private static bool ValidActivationCost(ActivationCost? cost) =>
        cost is not null &&
        (cost.SacrificeSelf || cost.DiscardSelf || cost.Mana is not null) &&
        ValidManaCost(cost.Mana) &&
        cost.Life is null or > 0 &&
        !(cost.Life is not null && cost.LifeFromCommanderColorIdentity);

    private static bool ValidActivationCostForZone(Zone zone, ActivationCost cost) => zone switch
    {
        Zone.Hand => cost is { Tap: false, SacrificeSelf: false, DiscardSelf: true, Mana: { Generic: > 0 } mana } &&
            mana is { White: 0, Blue: 0, Black: 0, Red: 0, Green: 0, Colorless: 0 },
        _ => !cost.DiscardSelf,
    };

    /// <summary>A mana cost is absent, or has no negative amount and at least one positive amount.</summary>
    private static bool ValidManaCost(Cost? cost)
    {
        if (cost is null)
        {
            return true;
        }

        ImmutableArray<long> amounts = [cost.White, cost.Blue, cost.Black, cost.Red, cost.Green, cost.Colorless, cost.Generic];
        return amounts.All(static amount => amount >= 0) && amounts.Any(static amount => amount > 0);
    }

    private static bool ValidManaProduction(ManaProduction production)
    {
        if (production is null || production.Amount <= 0 || !ValidRestriction(production.Restriction))
        {
            return false;
        }

        return production.Color switch
        {
            "commander_identity_choice" or "opponent_land_choice" => production.Choices is null,
            "choice" => production.Choices is { IsDefaultOrEmpty: false } choices &&
                choices.All(ColoredManaColors.Contains) && IsDistinct(choices),
            var color => production.Choices is null && ManaColors.Contains(color),
        };
    }

    private static bool ValidRestriction(ManaRestriction? restriction) =>
        restriction is null ||
        (restriction.Type == "cast_card_type" && !restriction.CardTypes.IsDefaultOrEmpty &&
         restriction.CardTypes.All(static cardType => !string.IsNullOrEmpty(cardType)));

    private static bool IsSelectable(string color) => color is "choice" or "commander_identity_choice" or "opponent_land_choice";

    private static bool IsBasicLandSubtypePair(ImmutableArray<string> subtypes) =>
        OrEmpty(subtypes) is [var first, var second] && first != second &&
        BasicLandSubtypes.Contains(first) && BasicLandSubtypes.Contains(second);

    private static bool IsPositiveAmount(DrawCardsEffect draw) => !draw.AmountIsX && draw.Amount > 0;

    /// <summary>An X amount carries no fixed amount.</summary>
    private static bool IsX(DrawCardsEffect draw) => draw is { AmountIsX: true, Amount: 0 };

    /// <summary>Whether printed text is a whole signed integer, such as <c>2</c> or <c>-1</c>.</summary>
    internal static bool IsIntegerStat(string? value) =>
        value is not null && long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);

    private static bool IsDistinct(ImmutableArray<string> values) =>
        values.Distinct(StringComparer.Ordinal).Count() == values.Length;

    private static ImmutableArray<T> OrEmpty<T>(ImmutableArray<T> values) => values.IsDefault ? [] : values;
}
