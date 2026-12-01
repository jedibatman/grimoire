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
/// and probes each lowered record. It runs twice under the seed <c>generated-scenario:&lt;oracle id&gt;</c>.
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
            TestCards.Supported(ArtifactSpellId, "Generated Artifact", ["Artifact"], manaCost: "{2}"),
            TestCards.Supported(AuraSpellId, "Generated Aura", ["Enchantment"], effects: [new AttachmentEffect("creature")], manaCost: "{2}", typeLine: "Enchantment — Aura", subtypes: ["Aura"]),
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
        if (Abilities(capability).Any(static ability => ability is TriggeredAbility { Effect: ExileGraveyardEffect }))
        {
            // A graveyard exile has something to exile in every graveyard it could target.
            foreach (var seat in seats)
            {
                game = ManaTestGames.Place(game, bundle, seat.PlayerId!, Zone.Graveyard, TestCards.Card(VanillaId));
            }
        }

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
                case TriggeredAbility { Event: "enters_battlefield", Source: "self", Effect: ScryEffect } when Applied(game, "scry").IsEmpty:
                    return "scry trigger";
                case TriggeredAbility { Event: "enters_battlefield", Source: "self", Effect: ScryEffect }:
                    break;
                case TriggeredAbility { Event: "enters_battlefield", Source: "self", Effect: ExileGraveyardEffect } when !GraveyardExiled(game):
                    return "exile graveyard trigger";
                case TriggeredAbility { Event: "enters_battlefield", Source: "self", Effect: ExileGraveyardEffect }:
                    break;
                case ManaAbility mana when ManaProbe(game, capability, card, mana) is { } failure:
                    return failure;
                case ManaAbility:
                    break;
                case ActivatedAbility activated when ActivatedProbe(game, capability, card, activated) is { } failure:
                    return failure;
                case ActivatedAbility:
                    break;
                default:
                    return "no probe for " + KindName(ability);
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
                case EntersTappedEffect
                    or EntersTappedUnlessControllerControlsLandSubtypeEffect
                    or EntersTappedUnlessControllerControlsBasicLandsEffect
                    or EntersTappedUnlessControllerControlsOtherLandsEffect
                    or EntersTappedUnlessOpponentsControlLandsEffect
                    or EntersTappedUnlessPaysLifeEffect
                    or EntersTappedUnlessRevealsLandSubtypeEffect when !card.Tapped:
                    // The scenario leaves each condition unmet: no other lands, no matching card in hand, no life paid.
                    return "enters tapped";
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
                case StaticUntapEffect when StaticUntapProbe(game, card) is { } failure:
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
    private static string? ManaProbe(GameState game, CardCapability capability, GameObject card, ManaAbility mana)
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
        var observed =
            fixedColors.All(production => Amount(after, production.Color) - Amount(before, production.Color) + Paid(cost, production.Color) == production.Amount) &&
            Total(after) - Total(before) + Total(cost) == mana.Produces.Sum(static production => production.Amount) &&
            activated.Value.Players[Controller].Life == life - damage - (mana.Cost.Life ?? 0);
        return observed ? null : "mana ability";
    }

    /// <summary>
    /// The activated ability probe, or null when it passes: from the battlefield with the permanent
    /// untapped, or from hand with a second copy there, its mana paid from activated sources, it is
    /// activated through its published action with the first published options, the stack resolves,
    /// and each effect and self cost is observed. A search finds a synthetic basic land placed on top
    /// of the library, and an artifact untap has a tapped synthetic artifact to choose.
    /// </summary>
    private static string? ActivatedProbe(GameState game, CardCapability capability, GameObject card, ActivatedAbility ability)
    {
        var probe = game;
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
                var color = search.Selector.Type == "land_subtype"
                    ? BasicColors.First(basic => search.Selector.LandSubtypes.Contains(basic.Name, StringComparer.Ordinal)).Color
                    : "G";
                probe = Add(probe, Controller, Zone.Library, [BasicId(color)], top: true).Game;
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
        var observed =
            after.Hand.Length == hand - leftHand + draws &&
            after.Library.Length == library - draws - (searched is null ? 0 : 1) &&
            resolved.Players[Controller].Life == life - (ability.Cost.Life ?? 0) - (ability.Cost.LifeFromCommanderColorIdentity ? CommanderColors : 0) &&
            (!(ability.Cost.SacrificeSelf || ability.Cost.DiscardSelf) || after.Graveyard.Any(candidate => candidate.CardId == capability.OracleCardId)) &&
            (!ability.Effects.OfType<ScryEffect>().Any() || Applied(resolved, "scry").Length > Applied(game, "scry").Length) &&
            (!ability.Effects.OfType<UntapEffect>().Any() || TappedArtifacts(resolved) < tappedArtifacts) &&
            (searched is null || after.Battlefield.Where(land => !battlefieldBefore.Contains(land.Id)).ToImmutableArray() is [var found] &&
                found.CardId.StartsWith("generated-scenario-basic-", StringComparison.Ordinal) &&
                found.Tapped == (searched.EntersTapped && !(searched.UntapIf is { } untapIf && landsAfter >= untapIf.MinLands)));
        return observed ? null : "activated ability";
    }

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
    private static string? StaticUntapProbe(GameState game, GameObject card)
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
    private static (GameState Game, ImmutableArray<string> Ids) Add(GameState game, string playerId, Zone zone, ImmutableArray<string> cardIds, bool top = false)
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
        _ => throw new ArgumentOutOfRangeException(nameof(zone), zone, "The probes add objects only to these zones."),
    };

    /// <summary>The number of colors in the synthetic commander's color identity.</summary>
    private const long CommanderColors = 1;

    /// <summary>A synthetic blue commander in the controller's command zone, with its tax entry.</summary>
    private static GameState WithCommander(GameState game)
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
        CapabilityAbility or CapabilityEffect => System.Text.Encoding.UTF8.GetString(CanonicalWriter.BytesOf(record)).Split('"')[3],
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
