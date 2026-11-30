using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>Mana pools, mana abilities, color choices, and payment.</summary>
public sealed partial record GameState
{
    private const string ColorInput = "color";
    private const string ChoiceColor = "choice";
    private const string CommanderIdentityChoice = "commander_identity_choice";
    private const string OpponentLandChoice = "opponent_land_choice";

    /// <summary>Activates the mana ability <paramref name="args"/> names, with any color choice.</summary>
    internal RulesResult<GameState> ActivateManaAbility(string playerId, RulesMap args)
    {
        if ((PriorityActionError(playerId) ?? DrawStepPendingError(playerId)) is { } error)
        {
            return RulesResult.Failure<GameState>(error);
        }

        if (Text(args, "object_id") is not { } objectId || !TryReadIndex(args, out var abilityIndex))
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.InvalidTrustedInput);
        }

        var card = Players[playerId].Zones.Battlefield.FirstOrDefault(candidate => string.Equals(candidate.Id, objectId, StringComparison.Ordinal));
        if (card is null)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.ObjectNotOnBattlefield);
        }

        var abilities = ManaAbilitiesOf(card);
        if (abilityIndex >= abilities.Length)
        {
            return RulesResult.Failure<GameState>(RulesErrorCodes.UnknownManaAbility);
        }

        var ability = abilities[(int)abilityIndex];
        return PayManaAbilityCost(playerId, card, ability).Then(paid => paid.ProducedMana(playerId, ability, args).Then(produced =>
        {
            var game = paid.UpdateBattlefieldObject(playerId, card.Id, current => current with { Tapped = current.Tapped || ability.Cost.Tap });
            game = game with
            {
                ManaPools = game.ManaPools.SetItem(playerId, ManaPayment.Add(game.ManaPoolOf(playerId), produced)),
                PriorityPassPlayerIds = [],
            };
            game = game.AppendEvent(
                GameEventTypes.ManaAbilityActivated,
                playerId,
                card.Id,
                Zone.Battlefield,
                RulesValue.Map([("card_id", card.CardId), ("ability_index", abilityIndex), ("produced", ManaPayment.ProducedValue(produced))]),
                EventCause.ForManaAbility(playerId, card, abilityIndex, null));
            return RulesResult.Success(game.ApplyManaAbilityEffects(playerId, card, ability, abilityIndex));
        }));
    }

    /// <summary>True when the player controls at least <paramref name="minLands"/> lands.</summary>
    internal bool ControlsMinimumLands(string playerId, long minLands) =>
        Players.TryGetValue(playerId, out var player) && player.Zones.Battlefield.Count(IsLand) >= minLands;

    /// <summary>The player's mana pool; empty when the player has none.</summary>
    internal ManaPool ManaPoolOf(string playerId) => ManaPools.TryGetValue(playerId, out var pool) ? pool : new ManaPool();

    /// <summary>An object's mana abilities, indexed among themselves.</summary>
    internal static ImmutableArray<ManaAbility> ManaAbilitiesOf(GameObject card) => [.. card.Characteristics.Abilities.OfType<ManaAbility>()];

    /// <summary>
    /// True when the ability's costs can be paid now and any color choice it needs has at least
    /// one option.
    /// </summary>
    internal bool ManaAbilityActivatable(string playerId, GameObject card, ManaAbility ability) =>
        PayManaAbilityCost(playerId, card, ability).IsSuccess &&
        (!RequiresManaColorChoice(ability) || !ManaColorChoices(playerId, ability).IsEmpty);

    /// <summary>The color input of an ability that produces a chosen color; none otherwise.</summary>
    internal ImmutableArray<ActionInput> ManaAbilityInputs(string playerId, ManaAbility ability) => RequiresManaColorChoice(ability)
        ?
        [
            new ActionInput
            {
                Key = ColorInput,
                Kind = "mana_color",
                Options = [.. ManaColorChoices(playerId, ability).Select(static color => ColorOption(color))],
                Visibility = InputVisibility.Controller,
            },
        ]
        : [];

    /// <summary>The ability's cost as a legal action describes it.</summary>
    internal static ActivationCostRequest ManaAbilityCostRequest(GameObject card, ManaAbility ability, long abilityIndex) => new()
    {
        ObjectId = card.Id,
        AbilityIndex = abilityIndex,
        Tap = ability.Cost.Tap,
        Mana = ability.Cost.Mana,
        Life = PositiveOrZero(ability.Cost.Life),
    };

    /// <summary>
    /// The colors in the player's commanders' color identities: every commander they own, in any
    /// zone or on the stack (rule 903.4).
    /// </summary>
    internal ImmutableArray<ManaColor> CommanderColors(string playerId)
    {
        if (!Players.ContainsKey(playerId))
        {
            return [];
        }

        var identity = Players.Values
            .SelectMany(static player => player.Zones.Library
                .Concat(player.Zones.Hand)
                .Concat(player.Zones.Battlefield)
                .Concat(player.Zones.Graveyard)
                .Concat(player.Zones.Exile)
                .Concat(player.Zones.Command))
            .Concat(Stack.Select(static item => item.Card).OfType<GameObject>())
            .Where(card => string.Equals(card.OwnerId, playerId, StringComparison.Ordinal))
            .Where(card => card.CommanderDesignationId is { } designationId && Commander.Tax.ContainsKey(designationId))
            .SelectMany(static card => card.Characteristics.ColorIdentity)
            .Select(ColoredOrNull)
            .ToImmutableArray();
        return [.. ManaPayment.Colors.Where(color => identity.Contains(color))];
    }

    private static long PositiveOrZero(long? amount) => amount is > 0 ? amount.Value : 0;

    /// <summary>Reads the engine-bound <c>ability_index</c>.</summary>
    private static bool TryReadIndex(RulesMap args, out long index)
    {
        index = args.Entries.TryGetValue("ability_index", out var value) && value is RulesInteger integer ? integer.Value : -1;
        return index >= 0;
    }

    private static ManaColor? ColoredOrNull(string code) =>
        ManaPayment.TryParseColor(code, out var color) && color != ManaColor.Colorless ? color : null;

    private static ActionInputOption ColorOption(ManaColor color)
    {
        var name = CanonicalNames.Of(color);
        return new ActionInputOption { Id = name, Label = name, Value = name };
    }

    private static bool IsChoice(ManaProduction production) =>
        production.Color is ChoiceColor or CommanderIdentityChoice or OpponentLandChoice;

    private static bool RequiresManaColorChoice(ManaAbility ability) => ability.Produces.Any(IsChoice);

    private string? DrawStepPendingError(string playerId) => DrawStepPending(playerId) ? RulesErrorCodes.DrawStepPending : null;

    /// <summary>The colors the ability's choices may name, entry by entry, without repeats.</summary>
    private ImmutableArray<ManaColor> ManaColorChoices(string playerId, ManaAbility ability) =>
        [.. ability.Produces.Where(IsChoice).SelectMany(production => ProductionChoices(playerId, production, [])).Distinct()];

    /// <summary>
    /// The colors one produced entry could add: a choice's listed colors, the commander colors, the
    /// opponents' land colors, or a fixed color. Colorless is never a choice.
    /// </summary>
    private ImmutableArray<ManaColor> ProductionChoices(string playerId, ManaProduction production, ImmutableArray<string> visited) =>
        production.Color switch
        {
            ChoiceColor => [.. (production.Choices ?? []).Select(ColoredOrNull).OfType<ManaColor>()],
            CommanderIdentityChoice => CommanderColors(playerId),
            OpponentLandChoice => OpponentLandColors(playerId, visited),
            var code => ColoredOrNull(code) is { } color ? [color] : [],
        };

    /// <summary>
    /// The colors the opponents' lands could produce. A land that itself produces a color an
    /// opponent's land could produce asks from its controller's side; <paramref name="visited"/>
    /// stops the question going round the table.
    /// </summary>
    private ImmutableArray<ManaColor> OpponentLandColors(string playerId, ImmutableArray<string> visited)
    {
        if (visited.Contains(playerId, StringComparer.Ordinal))
        {
            return [];
        }

        var seen = visited.Add(playerId);
        var producible = OpponentBattlefieldObjects(playerId)
            .Where(IsLand)
            .SelectMany(land => ManaAbilitiesOf(land)
                .SelectMany(static ability => ability.Produces)
                .SelectMany(production => ProductionChoices(land.ControllerId, production, seen)))
            .ToImmutableArray();
        return [.. ManaPayment.Colors.Where(color => producible.Contains(color))];
    }

    /// <summary>
    /// Pays a mana ability's costs in order: its land condition, the tap, mana from the pool, then
    /// life, which emits <c>life_paid</c>.
    /// </summary>
    private RulesResult<GameState> PayManaAbilityCost(string playerId, GameObject card, ManaAbility ability)
    {
        if (ability.Condition is { } condition)
        {
            if (condition.MinLands <= 0)
            {
                return RulesResult.Failure<GameState>(RulesErrorCodes.UnsupportedManaAbilityCondition);
            }

            if (!ControlsMinimumLands(playerId, condition.MinLands))
            {
                return RulesResult.Failure<GameState>(RulesErrorCodes.ConditionNotMet, "controller_controls_lands");
            }
        }

        if (TapCostError(card, ability.Cost.Tap) is { } tapError)
        {
            return RulesResult.Failure<GameState>(tapError);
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

        var life = PositiveOrZero(ability.Cost.Life);
        if (life == 0)
        {
            return RulesResult.Success(game);
        }

        var player = game.Players[playerId];
        return player.Life < life
            ? RulesResult.Failure<GameState>(RulesErrorCodes.InsufficientLife)
            : RulesResult.Success(game.LowerLife(player, life, EventCause.Cost(playerId, card, null))
                .AppendEvent(GameEventTypes.LifePaid, playerId, null, null, OneEntryMap("amount", life), EventCause.Cost(playerId, card, null)));
    }

    /// <summary>The error a tap cost meets: the object is tapped, or it is a creature with summoning sickness.</summary>
    private static string? TapCostError(GameObject card, bool taps) =>
        !taps ? null
        : card.Tapped ? RulesErrorCodes.ObjectTapped
        : card.SummoningSick && card.Characteristics.IsCreature ? RulesErrorCodes.SummoningSick
        : null;

    /// <summary>
    /// The mana an ability adds. A choice entry takes the caller's <c>color</c>, which must be one
    /// the entry allows; a fixed entry adds its own color.
    /// </summary>
    private RulesResult<ManaPool> ProducedMana(string playerId, ManaAbility ability, RulesMap args)
    {
        var produced = new ManaPool();
        foreach (var production in ability.Produces)
        {
            ManaColor color;
            if (IsChoice(production))
            {
                var chosen = ChosenColor(args, ProductionChoices(playerId, production, []));
                if (!chosen.IsSuccess)
                {
                    return RulesResult.Failure<ManaPool>(chosen.Error);
                }

                color = chosen.Value;
            }
            else if (!ManaPayment.TryParseColor(production.Color, out color))
            {
                return RulesResult.Failure<ManaPool>(RulesErrorCodes.InvalidManaColor);
            }

            var amount = production.Amount > 0 ? production.Amount : 0;
            produced = production.Restriction is { } restriction
                ? produced with { Restricted = produced.Restricted.Add(new RestrictedMana { Color = color, Amount = amount, Restriction = restriction }) }
                : ManaPayment.AddAmount(produced, color, amount);
        }

        return RulesResult.Success(produced);
    }

    /// <summary>The caller's <c>color</c>: required, a color name or code, and one of <paramref name="allowed"/>.</summary>
    private static RulesResult<ManaColor> ChosenColor(RulesMap args, ImmutableArray<ManaColor> allowed)
    {
        if (!args.Entries.TryGetValue(ColorInput, out var value) || value is RulesNull)
        {
            return RulesResult.Failure<ManaColor>(RulesErrorCodes.ManaColorChoiceRequired);
        }

        return value is RulesText { Value: var text } &&
               ManaPayment.TryParseColor(text, out var color) &&
               allowed.Contains(color)
            ? RulesResult.Success(color)
            : RulesResult.Failure<ManaColor>(RulesErrorCodes.InvalidManaColor);
    }

    /// <summary>Applies a mana ability's own effects; only damage to its controller is modeled.</summary>
    private GameState ApplyManaAbilityEffects(string playerId, GameObject card, ManaAbility ability, long abilityIndex)
    {
        var game = this;
        foreach (var damage in ability.Effects.OfType<DamageEffect>().Where(static effect => effect.Recipient == "controller"))
        {
            var amount = damage.Amount > 0 ? damage.Amount : 0;
            var player = game.Players[playerId];
            var cause = EventCause.ForManaAbility(playerId, card, abilityIndex, EffectName(damage));
            game = game.LowerLife(player, amount, cause).AppendEvent(
                GameEventTypes.ManaAbilityEffectApplied,
                playerId,
                card.Id,
                Zone.Battlefield,
                RulesValue.Map(
                [
                    ("ability_index", abilityIndex),
                    ("amount", amount),
                    ("card_id", card.CardId),
                    ("effect", "damage"),
                    ("recipient", "controller"),
                ]),
                cause);
        }

        return game;
    }
}
