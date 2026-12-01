using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Engine.Mana;
using Grimoire.GameRules.Tests.Engine.Turn;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Compilation;

/// <summary>
/// The generated smoke scenario of design Decision 10, built from a Complete card's compiled capability
/// alone. Seat 1 is in its first main phase with priority and an empty stack, controls one synthetic
/// mana source per mana point of the cost (a basic of the symbol's color, or a colorless source for
/// generic and <c>{C}</c>), a synthetic host creature when the card is an Aura, and a library of 10
/// synthetic vanilla cards. The harness activates each source through its published mana action,
/// casts or plays the card through its published action, passes priority until the stack is empty,
/// and probes each lowered record. It runs twice under the seed <c>generated-scenario:&lt;oracle id&gt;</c>.
/// </summary>
internal static class GeneratedScenario
{
    public const int StepLimit = 32;
    public const string SeedPrefix = "generated-scenario:";

    private const string Controller = "p1";
    private const string HandObject = "p1:hand:0";
    private const string VanillaId = "generated-scenario-vanilla";
    private const string HostId = "generated-scenario-host";
    private const string ColorlessSourceId = "generated-scenario-colorless";
    private const int LibrarySize = 10;

    private static ImmutableArray<(string Color, string Name)> BasicColors { get; } =
        [("W", "Plains"), ("U", "Island"), ("B", "Swamp"), ("R", "Mountain"), ("G", "Forest")];

    /// <summary>One run's result, the state it stopped in, a note for diagnostics, and what the probes compare against.</summary>
    internal sealed record Run(GeneratedScenarioResult Result, GameState? Final, string Detail, ProbeContext? Context = null);

    /// <summary>The Aura's host, if any, and seat 1's hand and library sizes right after the card left the hand.</summary>
    internal sealed record ProbeContext(string? HostObject, int HandBaseline, int LibraryBaseline);

    /// <summary>Runs the scenario twice and reports the first failure, or <c>Nondeterministic</c> when the final states differ.</summary>
    public static GeneratedScenarioResult Evaluate(CardCapability capability) => Combine(RunOnce(capability), RunOnce(capability));

    /// <summary>The scenario's result from its two runs.</summary>
    public static GeneratedScenarioResult Combine(Run first, Run second)
    {
        if (first.Result != GeneratedScenarioResult.Passed)
        {
            return first.Result;
        }

        if (second.Result != GeneratedScenarioResult.Passed)
        {
            return second.Result;
        }

        return first.Final!.StateHash == second.Final!.StateHash ? GeneratedScenarioResult.Passed : GeneratedScenarioResult.Nondeterministic;
    }

    /// <summary>
    /// One run. <paramref name="arrange"/> edits the starting state, which only the harness's own
    /// tests use to reach each failure.
    /// </summary>
    public static Run RunOnce(CardCapability capability, Func<GameState, GameState>? arrange = null)
    {
        ArgumentNullException.ThrowIfNull(capability);
        var isLand = (capability.CardTypes.IsDefault ? [] : capability.CardTypes).Contains("Land", StringComparer.Ordinal);
        var manaCost = capability.ManaCosts.IsDefaultOrEmpty ? null : capability.ManaCosts[0];
        Cost? cost = null;
        if (!isLand && (manaCost?.Contains("{X}", StringComparison.Ordinal) == true || !ManaPayment.TryParseCost(manaCost, out cost)))
        {
            return new Run(GeneratedScenarioResult.CostUnpayable, null, "cost " + manaCost);
        }

        var sources = isLand ? [] : SourcesFor(cost);
        var hostToughness = Math.Max(2, 1 - HostToughnessChange(capability));
        var isAura = Effects(capability).OfType<AttachmentEffect>().Any();
        var bundle = TestCards.Bundle(
        [
            capability,
            TestCards.CreatureCapability(VanillaId, "Generated Vanilla", "{1}", 1, 1),
            TestCards.CreatureCapability(HostId, "Generated Host", "{1}", 2, hostToughness),
            TestCards.Supported(ColorlessSourceId, "Generated Colorless Source", ["Land"], abilities: [ProviderSupportMana("C")]),
            .. BasicColors.Select(static basic => TestCards.BasicLandCapability(BasicId(basic.Color), basic.Name, basic.Color)),
        ]);
        var battlefield = sources.Concat(isAura ? [HostId] : []).Select(static id => TestCards.Card(id)).ToImmutableArray();
        var hostObject = isAura ? "p1:battlefield:" + sources.Length.ToString(CultureInfo.InvariantCulture) : null;
        ImmutableArray<Seat> seats =
        [
            new Seat { PlayerId = Controller, Battlefield = battlefield },
            new Seat { PlayerId = "p2" },
            new Seat { PlayerId = "p3" },
            new Seat { PlayerId = "p4" },
        ];
        var game = TurnTestGames.AtStep(
            TestGames.CompleteSetup(TestGames.New(SeedPrefix + capability.OracleCardId, seats, bundle)),
            TurnPhase.Main,
            TurnStep.PrecombatMain);
        // Seats start with empty libraries, so no opening hand is drawn; the hand and library are placed after setup.
        game = ManaTestGames.Place(game, bundle, Controller, Zone.Library, Enumerable.Repeat(TestCards.Card(VanillaId), LibrarySize));
        game = ManaTestGames.Place(game, bundle, Controller, Zone.Hand, TestCards.Card(capability.OracleCardId));
        game = arrange is null ? game : arrange(game);

        for (var index = 0; index < sources.Length; index++)
        {
            var applied = ApplyPublished(game, Controller, "activate_mana:p1:battlefield:" + index.ToString(CultureInfo.InvariantCulture) + ":0");
            if (!applied.IsSuccess)
            {
                return new Run(GeneratedScenarioResult.RulesError, game, "mana source " + index.ToString(CultureInfo.InvariantCulture) + ": " + applied.Error.Code);
            }

            game = applied.Value;
        }

        var castId = isLand ? "play_land:" + HandObject : hostObject is null ? "cast:" + HandObject : "cast:" + HandObject + ":target:" + hostObject;
        if (!RulesEngine.LegalActions(game, Controller, Viewer.Seat(Controller)).Any(action => action.Id == castId))
        {
            return new Run(GeneratedScenarioResult.ActionUnavailable, game, castId);
        }

        var cast = ApplyPublished(game, Controller, castId);
        if (!cast.IsSuccess)
        {
            return new Run(GeneratedScenarioResult.RulesError, game, castId + ": " + cast.Error.Code);
        }

        game = cast.Value;
        var handBaseline = game.Players[Controller].Zones.Hand.Length;
        var libraryBaseline = game.Players[Controller].Zones.Library.Length;
        for (var step = 0; !game.Stack.IsEmpty; step++)
        {
            // Decision 10 caps the loop without naming a result for an overrun; it is reported as a rules error.
            if (step == StepLimit)
            {
                return new Run(GeneratedScenarioResult.RulesError, game, "step limit");
            }

            var actor = game.PriorityPlayerId!;
            var passed = ApplyPublished(game, actor, "pass_priority");
            if (!passed.IsSuccess)
            {
                return new Run(GeneratedScenarioResult.RulesError, game, "pass_priority by " + actor + ": " + passed.Error.Code);
            }

            game = passed.Value;
        }

        if (game.Events.Any(static gameEvent => gameEvent.Type == GameEventTypes.CapabilityEffectDeferred))
        {
            return new Run(GeneratedScenarioResult.EffectDeferred, game, "deferred");
        }

        var context = new ProbeContext(hostObject, handBaseline, libraryBaseline);
        var unobserved = UnobservedProbe(game, capability, context);
        return unobserved is null
            ? new Run(GeneratedScenarioResult.Passed, game, "passed", context)
            : new Run(GeneratedScenarioResult.ProbeUnobserved, game, unobserved, context);
    }

    /// <summary>
    /// Applies a published legal action through the untrusted boundary, answering each required
    /// declared input with its first published options.
    /// </summary>
    public static RulesResult<GameState> ApplyPublished(GameState game, string playerId, string actionId)
    {
        var action = RulesEngine.LegalActions(game, playerId, Viewer.Seat(playerId)).FirstOrDefault(action => action.Id == actionId);
        var answers = action is null
            ? []
            : action.Inputs
                .Where(static input => input.Required && !input.Options.IsEmpty)
                .Select(static input => KeyValuePair.Create(
                    input.Key,
                    input.Min is > 1 ? RulesValue.List(input.Options.Take((int)input.Min.Value).Select(static option => option.Value)) : input.Options[0].Value))
                .ToImmutableArray();
        return RulesEngine.ApplyLegalAction(game, playerId, Viewer.Seat(playerId), actionId, game.StateHash, answers);
    }

    /// <summary>
    /// The first probe that fails, named, or null when every lowered record's effect was observed.
    /// A record kind with no probe fails as unobserved.
    /// </summary>
    internal static string? UnobservedProbe(GameState game, CardCapability capability, ProbeContext context)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(capability);
        ArgumentNullException.ThrowIfNull(context);
        var (hostObject, handBaseline, libraryBaseline) = context;
        var card = game.Players[Controller].Zones.Battlefield.FirstOrDefault(card => card.CardId == capability.OracleCardId);
        if (card is null)
        {
            return "card not on the battlefield";
        }

        var host = hostObject is null ? null : game.Players[Controller].Zones.Battlefield.FirstOrDefault(card => card.Id == hostObject);
        var draws = 0L;
        foreach (var ability in Abilities(capability))
        {
            switch (ability)
            {
                case KeywordAbility keyword when !game.HasKeyword(card, keyword.Keyword):
                    return "keyword " + keyword.Keyword;
                case KeywordAbility:
                    break;
                case TriggeredAbility { Event: "enters_battlefield", Source: "self", Effect: DrawCardsEffect draw }:
                    draws += draw.Amount;
                    break;
                case ManaAbility mana when !ManaObserved(game, card, mana):
                    return "mana ability";
                case ManaAbility:
                    break;
                default:
                    return "no probe for " + ability.GetType().Name;
            }
        }

        if (game.Players[Controller].Zones.Hand.Length != handBaseline + draws || game.Players[Controller].Zones.Library.Length != libraryBaseline - draws)
        {
            return "draw " + draws.ToString(CultureInfo.InvariantCulture);
        }

        var hostPower = 2L;
        var hostToughness = Math.Max(2, 1 - HostToughnessChange(capability));
        foreach (var effect in Effects(capability))
        {
            switch (effect)
            {
                case CreatureCharacteristicsEffect stats when game.CurrentPower(card) != Stat(stats.Power) || game.CurrentToughness(card) != Stat(stats.Toughness):
                    return "characteristics";
                case CreatureCharacteristicsEffect:
                    break;
                case AttachmentEffect when host is null || card.AttachedToId != host.Id:
                    return "attachment";
                case AttachmentEffect:
                    break;
                case PowerToughnessModifierEffect { AppliesTo: "attached_host" } modifier:
                    hostPower += modifier.PowerDelta;
                    hostToughness += modifier.ToughnessDelta;
                    break;
                case KeywordModifierEffect { AppliesTo: "attached_host" } keywords when host is null || !keywords.AddKeywords.All(keyword => game.HasKeyword(host, keyword)):
                    return "host keywords";
                case KeywordModifierEffect { AppliesTo: "attached_host" }:
                    break;
                case IndestructibleEffect when !card.Characteristics.IsIndestructible:
                    return "indestructible";
                case IndestructibleEffect:
                    break;
                default:
                    return "no probe for " + effect.GetType().Name;
            }
        }

        return host is not null && (game.CurrentPower(host) != hostPower || game.CurrentToughness(host) != hostToughness) ? "host power and toughness" : null;
    }

    /// <summary>Whether activating the permanent's mana ability through its published action adds what it produces.</summary>
    private static bool ManaObserved(GameState game, GameObject card, ManaAbility mana)
    {
        var index = Abilities(card.Characteristics.Capability!).IndexOf(mana);
        var before = game.ManaPoolOf(Controller);
        var activated = ApplyPublished(game, Controller, "activate_mana:" + card.Id + ":" + index.ToString(CultureInfo.InvariantCulture));
        if (!activated.IsSuccess)
        {
            return false;
        }

        var after = activated.Value.ManaPoolOf(Controller);
        return mana.Produces.All(production => Amount(after, production.Color) - Amount(before, production.Color) == production.Amount);
    }

    private static long Amount(ManaPool pool, string color) => color switch
    {
        "W" => pool.White,
        "U" => pool.Blue,
        "B" => pool.Black,
        "R" => pool.Red,
        "G" => pool.Green,
        "C" => pool.Colorless,
        _ => -1,
    };

    private static ImmutableArray<string> SourcesFor(Cost? cost)
    {
        if (cost is null)
        {
            return [];
        }

        return
        [
            .. Enumerable.Repeat(BasicId("W"), (int)cost.White),
            .. Enumerable.Repeat(BasicId("U"), (int)cost.Blue),
            .. Enumerable.Repeat(BasicId("B"), (int)cost.Black),
            .. Enumerable.Repeat(BasicId("R"), (int)cost.Red),
            .. Enumerable.Repeat(BasicId("G"), (int)cost.Green),
            .. Enumerable.Repeat(ColorlessSourceId, (int)(cost.Colorless + cost.Generic)),
        ];
    }

    private static long HostToughnessChange(CardCapability capability) =>
        Effects(capability).OfType<PowerToughnessModifierEffect>().Where(static effect => effect.AppliesTo == "attached_host").Sum(static effect => effect.ToughnessDelta);

    private static ManaAbility ProviderSupportMana(string color) => new(new ManaAbilityCost(true, null, null), [new ManaProduction(color, 1, null, null)], null, []);

    private static string BasicId(string color) => "generated-scenario-basic-" + color.ToLowerInvariant();

    private static long Stat(string value) => long.Parse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

    private static ImmutableArray<CapabilityAbility> Abilities(CardCapability capability) => capability.Abilities.IsDefault ? [] : capability.Abilities;

    private static ImmutableArray<CapabilityEffect> Effects(CardCapability capability) => capability.Effects.IsDefault ? [] : capability.Effects;
}
