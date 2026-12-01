using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Engine.Mana;
using Grimoire.GameRules.Tests.Engine.Resolution;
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
/// and probes each lowered record. For an instant or sorcery every seat gets a library, seat 2 gets two
/// vanilla 1/1 creatures and a synthetic artifact to target, a search finds a synthetic basic on top
/// of the library, and a counterspell is cast after seat 2 casts a synthetic <c>{0}</c> sorcery and
/// the seats pass to seat 1; the spell is cast through its first published cast whose target is not
/// seat 1's. Every run also checks the caused events against the records' interaction signatures.
/// It runs twice under the seed <c>generated-scenario:&lt;oracle id&gt;</c>.
/// </summary>
internal static class GeneratedScenario
{
    public const int StepLimit = 32;

    /// <summary>The static untap probe's own limit on published actions while it advances turns.</summary>
    public const int UntapStepLimit = 256;
    public const string SeedPrefix = "generated-scenario:";

    private const string Controller = "p1";
    private const string HandObject = "p1:hand:0";
    private const string VanillaId = "generated-scenario-vanilla";
    private const string HostId = "generated-scenario-host";
    private const string ColorlessSourceId = "generated-scenario-colorless";
    private const string ArtifactSpellId = "generated-scenario-artifact";
    private const string AuraSpellId = "generated-scenario-aura";
    private const string CommanderId = "generated-scenario-commander";
    private const string CommanderDesignation = "p1:commander:0";
    private const string SorcerySpellId = "generated-scenario-sorcery";
    private const string XValueInput = "x_value";
    private const int LibrarySize = 10;

    /// <summary>The extra synthetic colorless sources an <c>{X}</c> cost gets, so the largest published X option is this.</summary>
    public const int XUnits = 2;

    private static ImmutableArray<(string Color, string Name)> BasicColors { get; } =
        [("W", "Plains"), ("U", "Island"), ("B", "Swamp"), ("R", "Mountain"), ("G", "Forest")];

    /// <summary>One run's result, the state it stopped in, a note for diagnostics, and what the probes compare against.</summary>
    internal sealed record Run(GeneratedScenarioResult Result, GameState? Final, string Detail, ProbeContext? Context = null);

    /// <summary>
    /// The Aura's host, if any, and seat 1's hand and library sizes right after the card left the hand;
    /// for a spell, also its chosen target, the X it was cast with, and the state just before the cast.
    /// </summary>
    internal sealed record ProbeContext(string? HostObject, int HandBaseline, int LibraryBaseline, string? Target = null, long XValue = 0, GameState? BeforeCast = null);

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
        var isSpell = IsSpell(capability);
        var counters = isSpell && Effects(capability).OfType<CounterSpellEffect>().Any();
        var manaCost = capability.ManaCosts.IsDefaultOrEmpty ? null : capability.ManaCosts[0];
        Cost? cost = null;
        if (!isLand && !ManaPayment.TryParseCost(manaCost, out cost))
        {
            return new Run(GeneratedScenarioResult.CostUnpayable, null, "cost " + manaCost);
        }

        // An {X} cost gets XUnits more colorless sources, and the cast takes the largest published X.
        var xSources = !isLand && manaCost?.Contains("{X}", StringComparison.Ordinal) == true ? XUnits : 0;
        var sources = isLand ? [] : SourcesFor(cost).AddRange(Enumerable.Repeat(ColorlessSourceId, xSources));
        var hostToughness = Math.Max(2, 1 - HostToughnessChange(capability));
        var isAura = Effects(capability).OfType<AttachmentEffect>().Any();
        var bundle = TestCards.Bundle(
        [
            capability,
            TestCards.CreatureCapability(VanillaId, "Generated Vanilla", "{1}", 1, 1),
            TestCards.CreatureCapability(HostId, "Generated Host", "{1}", 2, hostToughness),
            TestCards.Supported(ColorlessSourceId, "Generated Colorless Source", ["Land"], abilities: [ProviderSupportMana("C")]),
            TestCards.Supported(ArtifactSpellId, "Generated Artifact", ["Artifact"], manaCost: "{2}"),
            TestCards.Supported(AuraSpellId, "Generated Aura", ["Enchantment"], effects: [new AttachmentEffect("creature")], manaCost: "{2}", typeLine: "Enchantment — Aura", subtypes: ["Aura"]),
            TestCards.Supported(SorcerySpellId, "Generated Sorcery", ["Sorcery"], manaCost: "{0}"),
            .. BasicColors.Select(static basic => TestCards.BasicLandCapability(BasicId(basic.Color), basic.Name, basic.Color)),
        ]);
        var battlefield = sources.Concat(isAura ? [HostId] : []).Select(static id => TestCards.Card(id)).ToImmutableArray();
        var hostObject = isAura ? "p1:battlefield:" + sources.Length.ToString(CultureInfo.InvariantCulture) : null;
        // A spell's targets: two creatures and an artifact for an opponent, which a sweeper's damage or destruction also reaches.
        ImmutableArray<SeatCard> opponentBattlefield = isSpell ? [TestCards.Card(VanillaId), TestCards.Card(VanillaId), TestCards.Card(ArtifactSpellId)] : [];
        ImmutableArray<Seat> seats =
        [
            new Seat { PlayerId = Controller, Battlefield = battlefield },
            new Seat { PlayerId = "p2", Battlefield = opponentBattlefield },
            new Seat { PlayerId = "p3" },
            new Seat { PlayerId = "p4" },
        ];
        // A counterspell's spell is cast by seat 2 in its own main phase.
        var game = TurnTestGames.AtStep(
            TestGames.CompleteSetup(TestGames.New(SeedPrefix + capability.OracleCardId, seats, bundle)),
            TurnPhase.Main,
            TurnStep.PrecombatMain,
            counters ? "p2" : Controller);
        // Seats start with empty libraries, so no opening hand is drawn; the hand and library are placed after setup.
        foreach (var seat in isSpell ? seats : seats[..1])
        {
            game = ManaTestGames.Place(game, bundle, seat.PlayerId!, Zone.Library, Enumerable.Repeat(TestCards.Card(VanillaId), LibrarySize));
        }

        game = ManaTestGames.Place(game, bundle, Controller, Zone.Hand, TestCards.Card(capability.OracleCardId));
        foreach (var search in isSpell ? Effects(capability).OfType<SearchLibraryToBattlefieldEffect>() : [])
        {
            // A spell's search finds a synthetic basic of its first land type on top of the library.
            game = Add(game, Controller, Zone.Library, [BasicId(SearchColor(search))], top: true).Game;
        }
        if (Abilities(capability).Any(static ability => ability is TriggeredAbility { Effect: ExileGraveyardEffect }))
        {
            // A graveyard exile has something to exile in every graveyard it could target.
            foreach (var seat in seats)
            {
                game = ManaTestGames.Place(game, bundle, seat.PlayerId!, Zone.Graveyard, TestCards.Card(VanillaId));
            }
        }

        game = arrange is null ? game : arrange(game);
        if (counters)
        {
            // Seat 2 casts a synthetic sorcery and the seats pass until seat 1 receives priority.
            (game, var sorcery) = Add(game, "p2", Zone.Hand, [SorcerySpellId]);
            var castSorcery = ApplyPublished(game, "p2", "cast:" + sorcery[0]);
            if (!castSorcery.IsSuccess)
            {
                return new Run(GeneratedScenarioResult.RulesError, game, "cast:" + sorcery[0] + ": " + castSorcery.Error.Code);
            }

            game = castSorcery.Value;
            for (var step = 0; game.PriorityPlayerId != Controller; step++)
            {
                var passed = step == StepLimit ? null : ApplyPublished(game, game.PriorityPlayerId!, "pass_priority");
                if (passed is not { IsSuccess: true })
                {
                    return new Run(GeneratedScenarioResult.RulesError, game, "pass before the counterspell");
                }

                game = passed.Value;
            }
        }

        for (var index = 0; index < sources.Length; index++)
        {
            var applied = ApplyPublished(game, Controller, "activate_mana:p1:battlefield:" + index.ToString(CultureInfo.InvariantCulture) + ":0");
            if (!applied.IsSuccess)
            {
                return new Run(GeneratedScenarioResult.RulesError, game, "mana source " + index.ToString(CultureInfo.InvariantCulture) + ": " + applied.Error.Code);
            }

            game = applied.Value;
        }

        var castId = isLand ? "play_land:" + HandObject : hostObject is null ? CastId(game) : "cast:" + HandObject + ":target:" + hostObject;
        var castAction = RulesEngine.LegalActions(game, Controller, Viewer.Seat(Controller)).FirstOrDefault(action => action.Id == castId);
        if (castAction is null)
        {
            return new Run(GeneratedScenarioResult.ActionUnavailable, game, castId);
        }

        var beforeCast = game;
        var target = isSpell && castId.IndexOf(":target:", StringComparison.Ordinal) is var at and >= 0 ? castId[(at + ":target:".Length)..] : null;
        var xValue = castAction.Inputs.FirstOrDefault(static input => input.Key == XValueInput)?.Options.LastOrDefault()?.Value is RulesInteger { Value: var x } ? x : 0;
        // A spell's library search is an optional input, answered like an activated ability's.
        var cast = ApplyPublished(game, Controller, castId, isSpell);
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

        var context = new ProbeContext(hostObject, handBaseline, libraryBaseline, target, xValue, isSpell ? beforeCast : null);
        var observed = new List<GameState> { game };
        if (UnobservedProbe(game, capability, context, observed) is { } unobserved)
        {
            return new Run(GeneratedScenarioResult.ProbeUnobserved, game, unobserved, context);
        }

        return SignatureMismatch(observed, capability) is { } mismatch
            ? new Run(GeneratedScenarioResult.SignatureMismatch, game, mismatch, context)
            : new Run(GeneratedScenarioResult.Passed, game, "passed", context);
    }

    /// <summary>
    /// The signature check of design Decision 6, or null when it passes. Over the run and the states
    /// its probes reached, every event the card caused through one of its effect records has a type
    /// that kind's signature emits or a bookkeeping type, and each effect record whose signature
    /// emits anything caused at least one of those types.
    /// </summary>
    internal static string? SignatureMismatch(IEnumerable<GameState> states, CardCapability capability)
    {
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(capability);
        var records = Effects(capability).Concat(Abilities(capability).SelectMany(static ability => ability switch
        {
            ManaAbility mana => mana.Effects,
            ActivatedAbility activated => activated.Effects,
            TriggeredAbility triggered => [triggered.Effect],
            _ => [],
        })).ToImmutableArray();
        var emitsByKind = records.GroupBy(KindName, StringComparer.Ordinal).ToDictionary(
            static kind => kind.Key,
            static kind => kind.SelectMany(static record => InteractionSignatures.Of(record).Emits).ToImmutableHashSet(StringComparer.Ordinal),
            StringComparer.Ordinal);
        var caused = states.SelectMany(static state => state.Events)
            .Where(gameEvent => gameEvent.Cause.SourceCardId == capability.OracleCardId && gameEvent.Cause.Effect is not null)
            .ToImmutableArray();
        foreach (var gameEvent in caused.Where(static gameEvent => !InteractionSignatures.BookkeepingTypes.Contains(gameEvent.Type)))
        {
            if (!emitsByKind.TryGetValue(gameEvent.Cause.Effect!, out var emits) || !emits.Contains(gameEvent.Type))
            {
                return gameEvent.Type + " caused by " + gameEvent.Cause.Effect;
            }
        }

        foreach (var record in records)
        {
            var emits = InteractionSignatures.Of(record).Emits;
            if (!emits.IsEmpty && !caused.Any(gameEvent => gameEvent.Cause.Effect == KindName(record) && emits.Contains(gameEvent.Type, StringComparer.Ordinal)))
            {
                return KindName(record) + " caused none of " + string.Join(", ", emits);
            }
        }

        return null;
    }

    /// <summary>
    /// Applies a published legal action through the untrusted boundary, answering each required
    /// declared input with its first published options, and an X value with its largest.
    /// </summary>
    public static RulesResult<GameState> ApplyPublished(GameState game, string playerId, string actionId) => ApplyPublished(game, playerId, actionId, false);

    /// <summary>
    /// <see cref="ApplyPublished(GameState, string, string)"/>, also answering each optional input
    /// with its first published options when <paramref name="answerOptional"/> is set, as an
    /// activated ability's library search does.
    /// </summary>
    public static RulesResult<GameState> ApplyPublished(GameState game, string playerId, string actionId, bool answerOptional)
    {
        var action = RulesEngine.LegalActions(game, playerId, Viewer.Seat(playerId)).FirstOrDefault(action => action.Id == actionId);
        var answers = action is null
            ? []
            : action.Inputs
                .Where(input => (input.Required || answerOptional) && !input.Options.IsEmpty)
                .Select(static input => KeyValuePair.Create(
                    input.Key,
                    input.Key == XValueInput ? input.Options[^1].Value
                        : input.Min is > 1 ? RulesValue.List(input.Options.Take((int)input.Min.Value).Select(static option => option.Value))
                        : input.Options[0].Value))
                .ToImmutableArray();
        return RulesEngine.ApplyLegalAction(game, playerId, Viewer.Seat(playerId), actionId, game.StateHash, answers);
    }

    /// <summary>
    /// The first probe that fails, named, or null when every lowered record's effect was observed.
    /// A record kind with no probe fails as unobserved.
    /// </summary>
    internal static string? UnobservedProbe(GameState game, CardCapability capability, ProbeContext context, ICollection<GameState>? observed = null)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(capability);
        ArgumentNullException.ThrowIfNull(context);
        observed ??= [];
        var (hostObject, handBaseline, libraryBaseline, _, xValue, _) = context;
        var isSpell = IsSpell(capability);
        var card = (isSpell ? game.Players[Controller].Zones.Graveyard : game.Players[Controller].Zones.Battlefield).FirstOrDefault(card => card.CardId == capability.OracleCardId);
        if (card is null)
        {
            return isSpell ? "card not in the graveyard" : "card not on the battlefield";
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
                case TriggeredAbility { Event: "enters_battlefield", Source: "self", Effect: ScryEffect } when Applied(game, "scry").IsEmpty:
                    return "scry trigger";
                case TriggeredAbility { Event: "enters_battlefield", Source: "self", Effect: ScryEffect }:
                    break;
                case TriggeredAbility { Event: "enters_battlefield", Source: "self", Effect: ExileGraveyardEffect } when !GraveyardExiled(game):
                    return "exile graveyard trigger";
                case TriggeredAbility { Event: "enters_battlefield", Source: "self", Effect: ExileGraveyardEffect }:
                    break;
                case ManaAbility mana when ManaProbe(game, capability, card, mana, observed) is { } failure:
                    return failure;
                case ManaAbility:
                    break;
                case ActivatedAbility activated when ActivatedProbe(game, capability, card, activated, observed) is { } failure:
                    return failure;
                case ActivatedAbility:
                    break;
                default:
                    return "no probe for " + KindName(ability);
            }
        }

        foreach (var draw in Effects(capability).OfType<DrawCardsEffect>().Where(static draw => draw.Recipient == "controller"))
        {
            draws += draw.AmountIsX ? xValue : draw.Amount;
        }

        var searched = isSpell ? Effects(capability).OfType<SearchLibraryToBattlefieldEffect>().Count() : 0;
        if (game.Players[Controller].Zones.Hand.Length != handBaseline + draws || game.Players[Controller].Zones.Library.Length != libraryBaseline - draws - searched)
        {
            return "draw " + draws.ToString(CultureInfo.InvariantCulture);
        }

        if (isSpell)
        {
            return SpellProbe(game, capability, context);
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
                case EntersTappedEffect
                    or EntersTappedUnlessControllerControlsLandSubtypeEffect
                    or EntersTappedUnlessControllerControlsBasicLandsEffect
                    or EntersTappedUnlessControllerControlsOtherLandsEffect
                    or EntersTappedUnlessOpponentsControlLandsEffect
                    or EntersTappedUnlessPaysLifeEffect
                    or EntersTappedUnlessRevealsLandSubtypeEffect when !card.Tapped:
                    // The scenario leaves each condition unmet: no other lands, no matching card in hand, no life paid.
                    return "enters tapped";
                case EntersTappedUnlessPaysLifeEffect or EntersTappedUnlessRevealsLandSubtypeEffect when ConditionMetProbe(game, capability, effect, observed) is { } failure:
                    return failure;
                case EntersTappedEffect
                    or EntersTappedUnlessControllerControlsLandSubtypeEffect
                    or EntersTappedUnlessControllerControlsBasicLandsEffect
                    or EntersTappedUnlessControllerControlsOtherLandsEffect
                    or EntersTappedUnlessOpponentsControlLandsEffect
                    or EntersTappedUnlessPaysLifeEffect
                    or EntersTappedUnlessRevealsLandSubtypeEffect:
                    break;
                case CostReductionEffect reduction when CostReductionProbe(game, reduction) is { } failure:
                    return failure;
                case CostReductionEffect:
                    break;
                case StaticUntapEffect when StaticUntapProbe(game, card, observed) is { } failure:
                    return failure;
                case StaticUntapEffect:
                    break;
                case var metadata when MetadataOnlyRecords.Contains(metadata):
                    // A metadata-only record has no behavior to observe (design Decision 6).
                    break;
                default:
                    return "no probe for " + KindName(effect);
            }
        }

        return host is not null && (game.CurrentPower(host) != hostPower || game.CurrentToughness(host) != hostToughness) ? "host power and toughness" : null;
    }

    /// <summary>
    /// The mana ability probe, or null when it passes: with the permanent untapped and its condition
    /// met (enough synthetic lands, a commander for a commander-identity choice, an opponent's basic
    /// for an opponent-land choice) and its mana paid from activated sources, activating it through
    /// its published action adds each fixed color it produces and its total, and deals any damage it deals.
    /// </summary>
    private static string? ManaProbe(GameState game, CardCapability capability, GameObject card, ManaAbility mana, ICollection<GameState> observed)
    {
        var probe = Ready(game, card.Id);
        if (mana.Condition is { } condition)
        {
            var lands = probe.Players[Controller].Zones.Battlefield.Count(static land => land.Characteristics.CardTypes.Contains("Land", StringComparer.Ordinal));
            probe = Add(probe, Controller, Zone.Battlefield, [.. Enumerable.Repeat(ColorlessSourceId, (int)Math.Max(0, condition.MinLands - lands))]).Game;
        }

        if (mana.Produces.Any(static production => production.Color == "commander_identity_choice"))
        {
            probe = WithCommander(probe);
        }

        if (mana.Produces.Any(static production => production.Color == "opponent_land_choice"))
        {
            probe = Add(probe, "p2", Zone.Battlefield, [BasicId("G")]).Game;
        }

        if (Paid(probe, mana.Cost.Mana) is not { } paid)
        {
            return "mana ability cost";
        }

        // The published action indexes the object's mana abilities, which follow the capability's order.
        var index = capability.Abilities.OfType<ManaAbility>().ToImmutableArray().IndexOf(mana);
        var before = paid.ManaPoolOf(Controller);
        var life = paid.Players[Controller].Life;
        var activated = ApplyPublished(paid, Controller, "activate_mana:" + card.Id + ":" + index.ToString(CultureInfo.InvariantCulture));
        if (!activated.IsSuccess)
        {
            return "mana ability: " + activated.Error.Code;
        }

        var after = activated.Value.ManaPoolOf(Controller);
        var cost = mana.Cost.Mana ?? new Cost();
        var fixedColors = mana.Produces.Where(static production => Amount(new ManaPool(), production.Color) == 0);
        var damage = mana.Effects.OfType<DamageEffect>().Where(static effect => effect.Recipient == "controller").Sum(static effect => effect.Amount);
        var manaObserved =
            fixedColors.All(production => Amount(after, production.Color) - Amount(before, production.Color) + Paid(cost, production.Color) == production.Amount) &&
            Total(after) - Total(before) + Total(cost) == mana.Produces.Sum(static production => production.Amount) &&
            activated.Value.Players[Controller].Life == life - damage - (mana.Cost.Life ?? 0);
        observed.Add(activated.Value);
        return manaObserved ? null : "mana ability";
    }

    /// <summary>
    /// The activated ability probe, or null when it passes: from the battlefield with the permanent
    /// untapped, or from hand with a second copy there, its mana paid from activated sources, it is
    /// activated through its published action with the first published options, the stack resolves,
    /// and each effect and self cost is observed. A search finds a synthetic basic land placed on top
    /// of the library, and an artifact untap has a tapped synthetic artifact to choose.
    /// </summary>
    private static string? ActivatedProbe(GameState game, CardCapability capability, GameObject card, ActivatedAbility ability, ICollection<GameState> observed)
    {
        // A counterspell's run ends in seat 2's turn, so seat 1 takes priority to activate at instant speed.
        var probe = game with { PriorityPlayerId = Controller, PriorityPassPlayerIds = [] };
        var objectId = card.Id;
        if (ability.Zone == Zone.Hand)
        {
            (probe, var ids) = Add(probe, Controller, Zone.Hand, [capability.OracleCardId]);
            objectId = ids[0];
        }
        else
        {
            probe = Ready(probe, card.Id);
        }

        if (ability.Cost.LifeFromCommanderColorIdentity)
        {
            probe = WithCommander(probe);
        }

        foreach (var effect in ability.Effects)
        {
            if (effect is SearchLibraryToBattlefieldEffect search)
            {
                probe = Add(probe, Controller, Zone.Library, [BasicId(SearchColor(search))], top: true).Game;
            }
            else if (effect is UntapEffect { Target: "artifact" })
            {
                var (withArtifact, artifacts) = Add(probe, Controller, Zone.Battlefield, [ArtifactSpellId]);
                probe = EditObject(withArtifact, Controller, Zone.Battlefield, artifacts[0], static artifact => artifact with { Tapped = true });
            }
        }

        if (Paid(probe, ability.Cost.Mana) is not { } paid)
        {
            return "activated ability cost";
        }

        var source = ability.Zone == Zone.Hand
            ? paid.Players[Controller].Zones.Hand.Single(candidate => candidate.Id == objectId)
            : paid.Players[Controller].Zones.Battlefield.Single(candidate => candidate.Id == objectId);
        var index = GameState.ActivatedAbilitiesOf(source).IndexOf(ability);
        var zones = paid.Players[Controller].Zones;
        var (hand, library, life) = (zones.Hand.Length, zones.Library.Length, paid.Players[Controller].Life);
        var battlefieldBefore = zones.Battlefield.Select(static permanent => permanent.Id).ToImmutableHashSet(StringComparer.Ordinal);
        var activated = ApplyPublished(paid, Controller, "activate:" + objectId + ":" + index.ToString(CultureInfo.InvariantCulture), true);
        if (!activated.IsSuccess)
        {
            return "activated ability: " + activated.Error.Code;
        }

        var tappedArtifacts = TappedArtifacts(activated.Value);
        if (Resolved(activated.Value) is not { } resolved)
        {
            return "activated ability did not resolve";
        }

        var after = resolved.Players[Controller].Zones;
        var draws = ability.Effects.OfType<DrawCardsEffect>().Sum(static draw => draw.Amount);
        var leftHand = ability.Zone == Zone.Hand ? 1 : 0;
        var searched = ability.Effects.OfType<SearchLibraryToBattlefieldEffect>().FirstOrDefault();
        var landsAfter = after.Battlefield.Count(static land => land.Characteristics.CardTypes.Contains("Land", StringComparer.Ordinal));
        var activatedObserved =
            after.Hand.Length == hand - leftHand + draws &&
            after.Library.Length == library - draws - (searched is null ? 0 : 1) &&
            resolved.Players[Controller].Life == life - (ability.Cost.Life ?? 0) - (ability.Cost.LifeFromCommanderColorIdentity ? CommanderColors : 0) &&
            (!(ability.Cost.SacrificeSelf || ability.Cost.DiscardSelf) || after.Graveyard.Any(candidate => candidate.CardId == capability.OracleCardId)) &&
            (!ability.Effects.OfType<ScryEffect>().Any() || Applied(resolved, "scry").Length > Applied(game, "scry").Length) &&
            (!ability.Effects.OfType<UntapEffect>().Any() || TappedArtifacts(resolved) < tappedArtifacts) &&
            (searched is null || after.Battlefield.Where(land => !battlefieldBefore.Contains(land.Id)).ToImmutableArray() is [var found] &&
                found.CardId.StartsWith("generated-scenario-basic-", StringComparison.Ordinal) &&
                found.Tapped == (searched.EntersTapped && !(searched.UntapIf is { } untapIf && landsAfter >= untapIf.MinLands)));
        observed.Add(resolved);
        return activatedObserved ? null : "activated ability";
    }

    /// <summary>
    /// The met-condition probe of a shock land or a snarl, or null when it passes: a second copy is
    /// played from hand as a fresh land play, paying the life or revealing a synthetic basic of the
    /// first land type placed in hand, through the published inputs; it enters untapped, and the
    /// controller paid the life. The run itself observes the unmet condition.
    /// </summary>
    private static string? ConditionMetProbe(GameState game, CardCapability capability, CapabilityEffect condition, ICollection<GameState> observed)
    {
        var (probe, ids) = Add(game, Controller, Zone.Hand, [capability.OracleCardId]);
        probe = probe with { LandPlays = probe.LandPlays.Remove(Controller) };
        if (condition is EntersTappedUnlessRevealsLandSubtypeEffect reveal)
        {
            var color = BasicColors.First(basic => reveal.LandSubtypes.Contains(basic.Name, StringComparer.Ordinal)).Color;
            probe = Add(probe, Controller, Zone.Hand, [BasicId(color)]).Game;
        }

        var playId = "play_land:" + ids[0];
        var action = RulesEngine.LegalActions(probe, Controller, Viewer.Seat(Controller)).FirstOrDefault(action => action.Id == playId);
        if (action is null)
        {
            return "condition met: " + playId;
        }

        // The last option pays the life or reveals the one matching card.
        var answers = action.Inputs.Where(static input => !input.Options.IsEmpty).Select(static input => KeyValuePair.Create(input.Key, input.Options[^1].Value)).ToImmutableArray();
        var before = probe.Players[Controller].Zones.Battlefield.Select(static permanent => permanent.Id).ToImmutableHashSet(StringComparer.Ordinal);
        var played = RulesEngine.ApplyLegalAction(probe, Controller, Viewer.Seat(Controller), playId, probe.StateHash, answers);
        if (!played.IsSuccess)
        {
            return "condition met: " + played.Error.Code;
        }

        observed.Add(played.Value);
        var life = condition is EntersTappedUnlessPaysLifeEffect pay ? pay.Life : 0;
        return played.Value.Players[Controller].Zones.Battlefield.Where(permanent => !before.Contains(permanent.Id)).ToImmutableArray() is [{ Tapped: false } entered] &&
            entered.CardId == capability.OracleCardId &&
            played.Value.Players[Controller].Life == probe.Players[Controller].Life - life
            ? null
            : "condition met";
    }

    /// <summary>
    /// The spell probes, or null when each passes. The spell is in its owner's graveyard, and against
    /// the state just before the cast: a destroyed or exiled target moved to its owner's graveyard or
    /// exile, and an exiled creature's controller gained life equal to its power when the record says
    /// so; a countered spell left the stack for its owner's graveyard; damage to any target took a
    /// player's life or reached a creature; a targeted player drew the amount, X being the largest
    /// published option; a sweeper left no creature of the scenario's 1/1s, except that
    /// a sweep that spares enchanted creatures left exactly those; a search put the synthetic basic
    /// onto the battlefield; and the controller's life changed by
    /// each life loss and each life gain per destroyed creature.
    /// </summary>
    private static string? SpellProbe(GameState game, CardCapability capability, ProbeContext context)
    {
        var before = context.BeforeCast!;
        var target = context.Target;
        var creaturesBefore = Creatures(before);
        var lifeChange = 0L;
        foreach (var effect in Effects(capability))
        {
            switch (effect)
            {
                case DestroyEffect when !MovedTo(before, game, target, Zone.Graveyard):
                    return "destroy";
                case ExileEffect when !MovedTo(before, game, target, Zone.Exile):
                    return "exile";
                case ExileEffect { TargetControllerGainsLife: "power" } when !GainedPower(before, game, target!):
                    return "exile life gain";
                case DestroyEffect or ExileEffect:
                    break;
                case LoseLifeEffect { Recipient: "controller" } loss:
                    lifeChange -= loss.Amount;
                    break;
                case CounterSpellEffect when !Countered(before, game, target):
                    return "counter";
                case CounterSpellEffect:
                    break;
                case DamageEffect { Target: "any_target" } damage when !Damaged(before, game, target, damage.Amount):
                    return "damage";
                case DamageEffect { Target: "any_target" }:
                    break;
                case DrawCardsEffect { Recipient: "controller" }:
                    // Counted with the controller's draws.
                    break;
                case DrawCardsEffect { Recipient: "target_player" } draw when target is null || !game.Players.ContainsKey(target) ||
                    game.Players[target].Zones.Hand.Length != before.Players[target].Zones.Hand.Length + (draw.AmountIsX ? context.XValue : draw.Amount):
                    return "target player draw";
                case DrawCardsEffect { Recipient: "target_player" }:
                    break;
                case DestroyAllCreaturesEffect sweep when !Creatures(game).Select(static creature => creature.Id).SequenceEqual(Survivors(before, creaturesBefore, sweep), StringComparer.Ordinal):
                    return "destroy all creatures";
                case DestroyAllCreaturesEffect sweep:
                    lifeChange += (sweep.ControllerLifeGainPerDestroyed ?? 0) * (creaturesBefore.Length - Survivors(before, creaturesBefore, sweep).Length);
                    break;
                case DynamicDamageEffect { Amount: "creatures_on_battlefield", Scope: "all_creatures" } when !Creatures(game).IsEmpty:
                    return "damage each creature";
                case DynamicDamageEffect { Amount: "creatures_on_battlefield", Scope: "all_creatures" }:
                    break;
                case SearchLibraryToBattlefieldEffect search when game.Players[Controller].Zones.Battlefield
                    .Where(land => !before.Players[Controller].Zones.Battlefield.Any(existing => existing.Id == land.Id)).ToImmutableArray() is not [var found] ||
                    found.CardId != BasicId(SearchColor(search)) || found.Tapped != search.EntersTapped:
                    return "search";
                case SearchLibraryToBattlefieldEffect:
                    break;
                default:
                    return "no probe for " + KindName(effect);
            }
        }

        return game.Players[Controller].Life == before.Players[Controller].Life + lifeChange ? null : "life";
    }

    /// <summary>Whether the target left the battlefield for its owner's <paramref name="zone"/>.</summary>
    private static bool MovedTo(GameState before, GameState after, string? target, Zone zone)
    {
        var moved = Battlefields(before).FirstOrDefault(card => card.Id == target);
        if (moved is null || Battlefields(after).Any(card => card.Id == target))
        {
            return false;
        }

        var owner = moved.OwnerId;
        return ZoneOf(after.Players[owner].Zones, zone).Count(card => card.CardId == moved.CardId) == ZoneOf(before.Players[owner].Zones, zone).Count(card => card.CardId == moved.CardId) + 1;
    }

    /// <summary>Whether the exiled creature's controller gained life equal to its power.</summary>
    private static bool GainedPower(GameState before, GameState after, string target)
    {
        var exiled = Battlefields(before).Single(card => card.Id == target);
        return after.Players[exiled.ControllerId].Life == before.Players[exiled.ControllerId].Life + before.CurrentPower(exiled);
    }

    /// <summary>
    /// Whether the targeted spell left the stack for its owner's graveyard without resolving: the
    /// only stack item that resolved after the cast is the counterspell itself.
    /// </summary>
    private static bool Countered(GameState before, GameState after, string? target)
    {
        var spell = before.Stack.FirstOrDefault(item => item.Id == target)?.Card;
        return spell is not null && after.Stack.IsEmpty &&
            after.Events.Count(static gameEvent => gameEvent.Type == GameEventTypes.StackItemResolved) == before.Events.Count(static gameEvent => gameEvent.Type == GameEventTypes.StackItemResolved) + 1 &&
            after.Players[spell.OwnerId].Zones.Graveyard.Count(card => card.CardId == spell.CardId) == before.Players[spell.OwnerId].Zones.Graveyard.Count(card => card.CardId == spell.CardId) + 1;
    }

    /// <summary>Whether a targeted player lost the amount of life, or a targeted creature was marked with it or died.</summary>
    private static bool Damaged(GameState before, GameState after, string? target, long amount)
    {
        if (target is not null && before.Players.TryGetValue(target, out var player))
        {
            return after.Players[target].Life == player.Life - amount;
        }

        return MovedTo(before, after, target, Zone.Graveyard) || Battlefields(after).Any(card => card.Id == target && card.Damage == amount);
    }

    /// <summary>The creatures a sweep leaves: the enchanted ones when it destroys only unenchanted creatures, or none.</summary>
    private static ImmutableArray<string> Survivors(GameState before, ImmutableArray<GameObject> creatures, DestroyAllCreaturesEffect sweep) =>
    [
        .. creatures
            .Where(creature => sweep.Scope == "unenchanted_creatures" && Battlefields(before).Any(aura =>
                aura.AttachedToId == creature.Id && aura.Characteristics.Subtypes.Contains("Aura", StringComparer.Ordinal)))
            .Select(static creature => creature.Id),
    ];

    private static IEnumerable<GameObject> Battlefields(GameState game) => game.Players.Values.SelectMany(static player => player.Zones.Battlefield);

    internal static ImmutableArray<GameObject> Creatures(GameState game) =>
        [.. Battlefields(game).Where(static card => card.Characteristics.CardTypes.Contains("Creature", StringComparer.Ordinal))];

    /// <summary>
    /// The cast action: the untargeted cast when it is published, or else the first published cast
    /// whose target is not the controller or one of its objects.
    /// </summary>
    private static string CastId(GameState game)
    {
        var targeted = "cast:" + HandObject + ":target:";
        var casts = RulesEngine.LegalActions(game, Controller, Viewer.Seat(Controller))
            .Select(static action => action.Id)
            .Where(id => id == "cast:" + HandObject || id.StartsWith(targeted, StringComparison.Ordinal))
            .ToImmutableArray();
        return casts.FirstOrDefault(static id => id == "cast:" + HandObject)
            ?? casts.FirstOrDefault(id => id[targeted.Length..] is var target && target != Controller && !target.StartsWith(Controller + ":", StringComparison.Ordinal))
            ?? "cast:" + HandObject;
    }

    /// <summary>Whether the card's types are exactly Instant or exactly Sorcery.</summary>
    private static bool IsSpell(CardCapability capability) => !capability.CardTypes.IsDefault && capability.CardTypes is ["Instant"] or ["Sorcery"];

    /// <summary>The color code of the synthetic basic a search finds: its first land type's, or Forest's for any basic.</summary>
    private static string SearchColor(SearchLibraryToBattlefieldEffect search) =>
        search.Selector.Type == "land_subtype"
            ? BasicColors.First(basic => search.Selector.LandSubtypes.Contains(basic.Name, StringComparer.Ordinal)).Color
            : "G";

    /// <summary>
    /// The cost reduction probe, or null when it passes: a synthetic artifact or Aura spell costing
    /// {2} is cast from hand, at the host for an Aura, with one colorless mana in the pool.
    /// </summary>
    private static string? CostReductionProbe(GameState game, CostReductionEffect reduction)
    {
        var spell = reduction.Scope switch
        {
            "controller_artifact_spells" => ArtifactSpellId,
            "controller_aura_spells" => AuraSpellId,
            _ => null,
        };
        if (spell is null || reduction.Generic != 1)
        {
            return "cost reduction scope";
        }

        var (probe, ids) = Add(game, Controller, Zone.Hand, [spell]);
        var target = "";
        if (spell == AuraSpellId)
        {
            var (withHost, hosts) = Add(probe, Controller, Zone.Battlefield, [HostId]);
            probe = withHost;
            target = ":target:" + hosts[0];
        }

        if (Paid(probe, new Cost { Generic = 1 }) is not { } paid)
        {
            return "cost reduction sources";
        }

        var cast = ApplyPublished(paid, Controller, "cast:" + ids[0] + target);
        return cast.IsSuccess && cast.Value.ManaPoolOf(Controller) == new ManaPool() ? null : "cost reduction";
    }

    /// <summary>
    /// The static untap probe, or null when it passes: with the permanent tapped, published passes
    /// (and the draw, attack, block, and combat damage steps' own actions) advance turns, within <see cref="UntapStepLimit"/>, until
    /// another seat is the active player; the permanent is then untapped.
    /// </summary>
    private static string? StaticUntapProbe(GameState game, GameObject card, ICollection<GameState> observed)
    {
        var probe = EditObject(game, Controller, Zone.Battlefield, card.Id, static permanent => permanent with { Tapped = true });
        for (var step = 0; probe.ActivePlayerId == Controller || probe.Turn.Step == TurnStep.Untap; step++)
        {
            if (step == UntapStepLimit)
            {
                return "static untap step limit";
            }

            var actor = probe.PriorityPlayerId ?? probe.ActivePlayerId!;
            var ids = RulesEngine.LegalActions(probe, actor, Viewer.Seat(actor)).Select(static action => action.Id).ToImmutableArray();
            var next = ImmutableArray.Create("pass_priority", "draw", "declare_attackers", "declare_blockers", "assign_combat_damage").FirstOrDefault(ids.Contains);
            if (next is null)
            {
                return "static untap: no pass for " + actor + " in " + probe.Turn.Step + " [" + string.Join(" ", ids) + "]";
            }

            var applied = ApplyPublished(probe, actor, next);
            if (!applied.IsSuccess)
            {
                return "static untap: " + applied.Error.Code;
            }

            probe = applied.Value;
        }

        var permanent = probe.Players[Controller].Zones.Battlefield.FirstOrDefault(candidate => candidate.Id == card.Id);
        observed.Add(probe);
        return permanent is { Tapped: false } ? null : "static untap";
    }

    /// <summary>Whether an applied graveyard exile emptied a seeded graveyard.</summary>
    private static bool GraveyardExiled(GameState game) =>
        Applied(game, "exile_graveyard").Any(static applied => applied.Details.Entries.TryGetValue("exiled_count", out var count) && count is RulesInteger { Value: > 0 });

    /// <summary>Passes priority until the stack is empty, within <see cref="StepLimit"/>; null when a pass fails or the limit is reached.</summary>
    private static GameState? Resolved(GameState game)
    {
        for (var step = 0; !game.Stack.IsEmpty; step++)
        {
            if (step == StepLimit)
            {
                return null;
            }

            var passed = ApplyPublished(game, game.PriorityPlayerId!, "pass_priority");
            if (!passed.IsSuccess)
            {
                return null;
            }

            game = passed.Value;
        }

        return game;
    }

    /// <summary>
    /// The state after placing a synthetic source for each mana point of <paramref name="cost"/> and
    /// activating each through its published action, or null when one fails.
    /// </summary>
    private static GameState? Paid(GameState game, Cost? cost)
    {
        var (paid, ids) = Add(game, Controller, Zone.Battlefield, SourcesFor(cost));
        foreach (var id in ids)
        {
            var applied = ApplyPublished(paid, Controller, "activate_mana:" + id + ":0");
            if (!applied.IsSuccess)
            {
                return null;
            }

            paid = applied.Value;
        }

        return paid;
    }

    /// <summary>
    /// Appends objects to a zone, with characteristics derived from the game's bundle and identifiers
    /// <c>{player}:{zone}:probe-{n}</c>; library objects go on top when <paramref name="top"/> is set.
    /// </summary>
    internal static (GameState Game, ImmutableArray<string> Ids) Add(GameState game, string playerId, Zone zone, ImmutableArray<string> cardIds, bool top = false)
    {
        if (cardIds.IsEmpty)
        {
            return (game, []);
        }

        ImmutableArray<Seat> seats =
        [
            new Seat { PlayerId = "p1", Battlefield = [.. cardIds.Select(static id => TestCards.Card(id))] },
            new Seat { PlayerId = "p2" },
            new Seat { PlayerId = "p3" },
            new Seat { PlayerId = "p4" },
        ];
        var derived = TestGames.New("derive", seats, game.SnapshotBundle).Players["p1"].Zones.Battlefield;
        var player = game.Players[playerId];
        var existing = ZoneOf(player.Zones, zone);
        var zoneName = CanonicalNames.Of(zone);
        var objects = derived.Select((card, index) => card with
        {
            Id = playerId + ":" + zoneName + ":probe-" + (existing.Length + index).ToString(CultureInfo.InvariantCulture),
            OwnerId = playerId,
            ControllerId = playerId,
            Zone = zone,
            Tapped = false,
            SummoningSick = false,
        }).ToImmutableArray();
        var combined = top ? objects.AddRange(existing) : existing.AddRange(objects);
        var zones = zone switch
        {
            Zone.Library => player.Zones with { Library = combined },
            Zone.Hand => player.Zones with { Hand = combined },
            Zone.Battlefield => player.Zones with { Battlefield = combined },
            Zone.Graveyard => player.Zones with { Graveyard = combined },
            _ => throw new ArgumentOutOfRangeException(nameof(zone), zone, "The probes add objects only to these zones."),
        };
        return (game with { Players = game.Players.SetItem(playerId, player with { Zones = zones }) }, [.. objects.Select(static card => card.Id)]);
    }

    private static ImmutableArray<GameObject> ZoneOf(PlayerZones zones, Zone zone) => zone switch
    {
        Zone.Library => zones.Library,
        Zone.Hand => zones.Hand,
        Zone.Battlefield => zones.Battlefield,
        Zone.Graveyard => zones.Graveyard,
        Zone.Exile => zones.Exile,
        _ => throw new ArgumentOutOfRangeException(nameof(zone), zone, "The probes add objects only to these zones."),
    };

    /// <summary>The number of colors in the synthetic commander's color identity.</summary>
    private const long CommanderColors = 1;

    /// <summary>A synthetic blue commander in the controller's command zone, with its tax entry.</summary>
    internal static GameState WithCommander(GameState game)
    {
        var probe = TestGames.WithZone(game, Controller, Zone.Command, new SeatCard
        {
            CardId = CommanderId,
            Name = "Generated Commander",
            CommanderDesignationId = CommanderDesignation,
            Characteristics = new ObjectCharacteristics { ColorIdentity = ["U"] },
        });
        return probe with { Commander = probe.Commander with { Tax = probe.Commander.Tax.SetItem(CommanderDesignation, 0) } };
    }

    /// <summary>The permanent untapped and free of summoning sickness, so a tap cost can be paid.</summary>
    private static GameState Ready(GameState game, string objectId) =>
        EditObject(game, Controller, Zone.Battlefield, objectId, static card => card with { Tapped = false, SummoningSick = false });

    private static GameState EditObject(GameState game, string playerId, Zone zone, string objectId, Func<GameObject, GameObject> edit) =>
        TurnTestGames.EditZone(game, playerId, zone, card => card.Id == objectId ? edit(card) : card);

    private static int TappedArtifacts(GameState game) =>
        game.Players[Controller].Zones.Battlefield.Count(static card => card.Tapped && card.Characteristics.CardTypes.Contains("Artifact", StringComparer.Ordinal));

    private static ImmutableArray<GameEvent> Applied(GameState game, string effect) => ResolutionTestGames.Applied(game, effect);

    /// <summary>A mana amount of a cost by color code, generic paid as colorless.</summary>
    private static long Paid(Cost cost, string color) => color switch
    {
        "W" => cost.White,
        "U" => cost.Blue,
        "B" => cost.Black,
        "R" => cost.Red,
        "G" => cost.Green,
        "C" => cost.Colorless + cost.Generic,
        _ => 0,
    };

    private static long Total(ManaPool pool) => pool.White + pool.Blue + pool.Black + pool.Red + pool.Green + pool.Colorless;

    private static long Total(Cost cost) => cost.White + cost.Blue + cost.Black + cost.Red + cost.Green + cost.Colorless + cost.Generic;

    /// <summary>The record kind of an ability or effect, named in probe failures.</summary>
    private static string KindName(ICanonicalRecord record) => record switch
    {
        CapabilityEffect effect => GameState.EffectName(effect),
        CapabilityAbility => System.Text.Encoding.UTF8.GetString(CanonicalWriter.BytesOf(record)).Split('"')[3],
        _ => "record",
    };

    /// <summary>A pool's amount of a color code; a choice kind is not a color and has none.</summary>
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
