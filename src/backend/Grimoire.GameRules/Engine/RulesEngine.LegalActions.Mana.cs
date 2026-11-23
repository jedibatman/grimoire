using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>The land, mana-ability, activated-ability, and cast legal-action families.</summary>
public static partial class RulesEngine
{
    /// <summary>A <c>play_land</c> action for each playable land in hand, by object identifier.</summary>
    internal static ImmutableArray<GameAction> LandActions(GameState game, string playerId)
    {
        if (game.Status != GameStatus.Waiting || game.LandPlayWindowError(playerId) is not null)
        {
            return [];
        }

        var lands = game.Players[playerId].Zones.Hand.Where(GameState.IsLand);
        return
        [
            .. StableSort.ByOrdinal(lands, static card => card.Id).Select(card =>
            {
                var inputs = game.LandEntryInputs(playerId, card);
                return new GameAction
                {
                    Id = "play_land:" + card.Id,
                    PlayerId = playerId,
                    Type = ActionTypes.PlayLand,
                    Args = GameState.OneEntryMap("object_id", card.Id),
                    InputKeys = [.. inputs.Select(static input => input.Key)],
                    Inputs = inputs,
                };
            }),
        ];
    }

    /// <summary>An <c>activate_mana_ability</c> action for each activatable mana ability.</summary>
    internal static ImmutableArray<GameAction> ManaAbilityActions(GameState game, string playerId)
    {
        if (!MayActWithPriority(game, playerId))
        {
            return [];
        }

        var actions = game.Players[playerId].Zones.Battlefield.SelectMany(card => GameState.ManaAbilitiesOf(card)
            .Select((ability, index) => (Ability: ability, Index: (long)index))
            .Where(entry => game.ManaAbilityActivatable(playerId, card, entry.Ability))
            .Select(entry =>
            {
                var inputs = game.ManaAbilityInputs(playerId, entry.Ability);
                return new GameAction
                {
                    Id = "activate_mana:" + card.Id + ":" + IndexText(entry.Index),
                    PlayerId = playerId,
                    Type = ActionTypes.ActivateManaAbility,
                    Args = RulesValue.Map([("object_id", card.Id), ("ability_index", entry.Index)]),
                    InputKeys = [.. inputs.Select(static input => input.Key)],
                    Inputs = inputs,
                    Costs = [GameState.ManaAbilityCostRequest(card, entry.Ability, entry.Index)],
                };
            }));
        return SortByObjectThenIndex(actions);
    }

    /// <summary>An <c>activate_ability</c> action for each activatable non-mana ability.</summary>
    internal static ImmutableArray<GameAction> ActivatedAbilityActions(GameState game, string playerId)
    {
        if (!MayActWithPriority(game, playerId))
        {
            return [];
        }

        var zones = game.Players[playerId].Zones;
        var sources = zones.Battlefield.Select(static card => (Card: card, Zone: Zone.Battlefield))
            .Concat(zones.Hand.Select(static card => (Card: card, Zone: Zone.Hand)));
        var actions = sources.SelectMany(source => GameState.ActivatedAbilitiesOf(source.Card)
            .Select((ability, index) => (Ability: ability, Index: (long)index))
            .Where(entry => game.AbilityActivatable(playerId, source.Card, entry.Ability, source.Zone))
            .Select(entry =>
            {
                var inputs = game.ActivationInputs(playerId, entry.Ability);
                return new GameAction
                {
                    Id = "activate:" + source.Card.Id + ":" + IndexText(entry.Index),
                    PlayerId = playerId,
                    Type = ActionTypes.ActivateAbility,
                    Args = RulesValue.Map(
                    [
                        ("object_id", source.Card.Id),
                        ("ability_index", entry.Index),
                        ("source_zone", CanonicalNames.Of(source.Zone)),
                    ]),
                    InputKeys = [.. inputs.Select(static input => input.Key)],
                    Inputs = inputs,
                    Costs = [game.AbilityCostRequest(playerId, source.Card, entry.Ability, entry.Index)],
                };
            }));
        return SortByObjectThenIndex(actions);
    }

    /// <summary>A <c>cast_spell</c> action for each castable commander and target, by object identifier.</summary>
    internal static ImmutableArray<GameAction> CommanderCastActions(GameState game, string playerId) =>
        CastActions(game, playerId, game.Players[playerId].Zones.Command, Zone.Command, "cast_commander");

    /// <summary>A <c>cast_spell</c> action for each castable hand card and target, by object identifier.</summary>
    internal static ImmutableArray<GameAction> HandCastActions(GameState game, string playerId) =>
        CastActions(game, playerId, game.Players[playerId].Zones.Hand, Zone.Hand, "cast");

    /// <summary>
    /// Cast actions for the castable cards of one zone. An untargeted spell gets one action; a
    /// targeted spell gets one per legal target, with the target bound and named in the identifier.
    /// A spell whose target requirement is unsupported gets none.
    /// </summary>
    private static ImmutableArray<GameAction> CastActions(
        GameState game,
        string playerId,
        ImmutableArray<GameObject> cards,
        Zone sourceZone,
        string idPrefix)
    {
        if (game.Status != GameStatus.Waiting)
        {
            return [];
        }

        var castable = cards.Where(card => game.CastLegal(playerId, card, sourceZone));
        return
        [
            .. StableSort.ByOrdinal(castable, static card => card.Id).SelectMany(card =>
            {
                var inputs = game.CastInputs(playerId, card, sourceZone);
                var costs = game.CastingCostRequest(playerId, card, sourceZone) is { } request ? ImmutableArray.Create<ActionCostRequest>(request) : [];
                var baseArgs = RulesValue.Map([("object_id", card.Id), ("source_zone", CanonicalNames.Of(sourceZone))]);
                ImmutableArray<Target?> targets = GameState.TargetRequirementOf(card) is { } requirement
                    ? [.. game.TargetOptions(playerId, requirement)]
                    : ImmutableArray.Create((Target?)null);
                return targets.Select(target => new GameAction
                {
                    Id = idPrefix + ":" + card.Id + (target is null ? string.Empty : ":target:" + target.Id),
                    PlayerId = playerId,
                    Type = ActionTypes.CastSpell,
                    Args = target is null
                        ? baseArgs
                        : RulesValue.Map(baseArgs.Entries.SetItem("targets", RulesValue.List(ImmutableArray.Create<RulesValue>(GameState.TargetValue(target))))),
                    InputKeys = [.. inputs.Select(static input => input.Key)],
                    Inputs = inputs,
                    Costs = costs,
                });
            }),
        ];
    }

    /// <summary>The checks every priority action shares, plus no pending draw.</summary>
    private static bool MayActWithPriority(GameState game, string playerId) =>
        game.Status == GameStatus.Waiting &&
        string.Equals(game.PriorityPlayerId, playerId, StringComparison.Ordinal) &&
        game.Players.TryGetValue(playerId, out var player) &&
        !player.HasLost &&
        !game.SetupOpen &&
        !game.DrawStepPending(playerId);

    /// <summary>
    /// Sorts ability actions by source object identifier. The sort is stable and each object's
    /// abilities are listed in index order, so the index order holds within an object.
    /// </summary>
    private static ImmutableArray<GameAction> SortByObjectThenIndex(IEnumerable<GameAction> actions) =>
        StableSort.ByOrdinal(actions, static action => ((RulesText)action.Args.Entries["object_id"]).Value);

    private static string IndexText(long index) => index.ToString(CultureInfo.InvariantCulture);
}
