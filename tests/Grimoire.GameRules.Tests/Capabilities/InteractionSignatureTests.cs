using System.Collections.Immutable;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Engine.Mana;
using Grimoire.GameRules.Tests.Properties.Determinism;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Capabilities.InteractionCategory;
using static Grimoire.GameRules.Capabilities.InteractionSubject;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;
using Effects = Grimoire.GameRules.Tests.Engine.Resolution.ResolutionTestGames;

namespace Grimoire.GameRules.Tests.Capabilities;

/// <summary>
/// The declared interaction signatures: every ability and effect kind has one, each row of the
/// design table holds, every emitted type is an upper bound the walks respect, and every emitted
/// type is reached by some application of its kind.
/// </summary>
public sealed class InteractionSignatureTests
{
    private static readonly ManaAbility PainTap =
        new(new ManaAbilityCost(true, null, null), [ManaTestGames.ChoiceOf("B", "G")], null, [new DamageEffect(1, null, "controller")]);

    private static readonly ActivatedAbility FetchSearch = new(
        new ActivationCost(true, true, false, null, null, false),
        [new SearchLibraryToBattlefieldEffect(new SearchSelector("basic_land", []), true, true, null)],
        Zone.Battlefield);

    /// <summary>One row per effect kind and per value that changes its entries: the sample, its entries, and what it emits.</summary>
    internal static readonly ImmutableArray<(string Name, CapabilityEffect Effect, ImmutableArray<InteractionEntry> Entries, ImmutableArray<string> Emits)> EffectRows =
    [
        ("creature characteristics", new CreatureCharacteristicsEffect("2", "2"), [], []),
        ("enters tapped", new EntersTappedEffect(), [], []),
        ("enters tapped unless land subtype", new EntersTappedUnlessControllerControlsLandSubtypeEffect(["Forest"]), [], []),
        ("enters tapped unless basic lands", new EntersTappedUnlessControllerControlsBasicLandsEffect(2), [], []),
        ("enters tapped unless other lands", new EntersTappedUnlessControllerControlsOtherLandsEffect(2), [], []),
        ("enters tapped unless opponents' lands", new EntersTappedUnlessOpponentsControlLandsEffect(1), [], []),
        ("enters tapped unless pays life", new EntersTappedUnlessPaysLifeEffect(2), [], [GameEventTypes.LifePaid]),
        ("enters tapped unless reveals", new EntersTappedUnlessRevealsLandSubtypeEffect(["Forest", "Island"]), [], [GameEventTypes.CardRevealed]),
        ("no maximum hand size", new NoMaximumHandSizeEffect(), [], []),
        ("attachment", new AttachmentEffect("creature"), [], []),
        ("indestructible", new IndestructibleEffect(), [new(Protection, Self)], []),
        ("cost reduction", new CostReductionEffect("controller_artifact_spells", 1), [new(CostReduction, Controller)], []),
        (
            "library search",
            new SearchLibraryToBattlefieldEffect(new SearchSelector("land_subtype", ["Forest"]), false, true, null),
            [new(LandSearch, Controller)],
            [GameEventTypes.ObjectZoneChanged]
        ),
        (
            "static untap",
            new StaticUntapEffect("controller_artifacts", "each_other_player_untap_step"),
            [new(Untap, Controller)],
            [GameEventTypes.PermanentsUntapped]
        ),
        ("power and toughness modifier", new PowerToughnessModifierEffect("attached_host", "static", 1, 1), [new(StatModification, AttachedObject)], []),
        ("keyword modifier", new KeywordModifierEffect("attached_host", "static", ["flying"]), [new(KeywordGrant, AttachedObject)], []),
        (
            "draw for the controller",
            new DrawCardsEffect(2, false, "controller", null),
            [new(CardAdvantage, Controller)],
            [GameEventTypes.CardDrawn, GameEventTypes.DrawEffectFailed]
        ),
        (
            "draw for a target player",
            new DrawCardsEffect(0, true, "target_player", "player"),
            [new(CardAdvantage, Chosen)],
            [GameEventTypes.CardDrawn, GameEventTypes.DrawEffectFailed]
        ),
        ("scry", new ScryEffect(1), [new(CardSelection, Controller)], []),
        ("exile graveyard", new ExileGraveyardEffect("player"), [new(GraveyardHate, Chosen)], [GameEventTypes.ObjectZoneChanged]),
        ("lose life", new LoseLifeEffect(2, "controller"), [new(LifeLoss, Controller)], [GameEventTypes.LifeLost]),
        (
            "targeted damage",
            new DamageEffect(3, "any_target", null),
            [new(Removal, Chosen), new(LifeLoss, Chosen)],
            [GameEventTypes.DamageDealt, GameEventTypes.LifeLost]
        ),
        ("damage to the controller", new DamageEffect(1, null, "controller"), [new(LifeLoss, Controller)], [GameEventTypes.DamageDealt, GameEventTypes.LifeLost]),
        ("untap", new UntapEffect("artifact"), [new(Untap, Chosen)], []),
        ("dynamic damage", new DynamicDamageEffect("creatures_on_battlefield", "all_creatures"), [new(Removal, All)], [GameEventTypes.DamageDealt]),
        ("destroy", new DestroyEffect("creature"), [new(Removal, Chosen)], [GameEventTypes.ObjectZoneChanged]),
        ("exile", new ExileEffect("creature", null), [new(Removal, Chosen)], [GameEventTypes.LifeGained, GameEventTypes.ObjectZoneChanged]),
        (
            "exile with life gain",
            new ExileEffect("creature", "power"),
            [new(Removal, Chosen), new(LifeGain, Chosen)],
            [GameEventTypes.LifeGained, GameEventTypes.ObjectZoneChanged]
        ),
        (
            "sweeper",
            new DestroyAllCreaturesEffect("all_creatures", null, null),
            [new(Removal, All)],
            [GameEventTypes.LifeGained, GameEventTypes.ObjectZoneChanged]
        ),
        (
            "sweeper with life gain",
            new DestroyAllCreaturesEffect("all_creatures", 1, null),
            [new(Removal, All), new(LifeGain, Controller)],
            [GameEventTypes.LifeGained, GameEventTypes.ObjectZoneChanged]
        ),
        ("counter", new CounterSpellEffect("spell"), [new(Disruption, Chosen)], [GameEventTypes.ObjectZoneChanged]),
    ];

    /// <summary>One row per ability kind and per keyword group.</summary>
    internal static readonly ImmutableArray<(string Name, CapabilityAbility Ability, ImmutableArray<InteractionEntry> Entries, ImmutableArray<string> Emits)> AbilityRows =
    [
        ("mana ability", ManaTestGames.TapFor(ManaTestGames.Produce("C")), [new(InteractionCategory.ManaProduction, Controller)], [GameEventTypes.ManaAbilityActivated]),
        (
            "mana ability with damage",
            PainTap,
            [new(InteractionCategory.ManaProduction, Controller), new(LifeLoss, Controller)],
            [GameEventTypes.DamageDealt, GameEventTypes.LifeLost, GameEventTypes.ManaAbilityActivated]
        ),
        ("activated search", FetchSearch, [new(LandSearch, Controller)], [GameEventTypes.ObjectZoneChanged]),
        (
            "activated draw and untap",
            new ActivatedAbility(
                new ActivationCost(true, false, false, null, null, false),
                [new DrawCardsEffect(1, false, "controller", null), new UntapEffect("artifact"), new DrawCardsEffect(1, false, "controller", null)],
                Zone.Battlefield),
            [new(CardAdvantage, Controller), new(Untap, Chosen)],
            [GameEventTypes.CardDrawn, GameEventTypes.DrawEffectFailed]
        ),
        (
            "enters draw trigger",
            new TriggeredAbility("enters_battlefield", "self", new DrawCardsEffect(1, false, "controller", null)),
            [new(CardAdvantage, Controller)],
            [GameEventTypes.CardDrawn, GameEventTypes.DrawEffectFailed]
        ),
        ("flying", new KeywordAbility("flying"), [new(Evasion, Self)], []),
        ("defender", new KeywordAbility("defender"), [new(Blocking, Self)], []),
        ("reach", new KeywordAbility("reach"), [new(Blocking, Self)], []),
        ("vigilance", new KeywordAbility("vigilance"), [new(Blocking, Self)], []),
    ];

    public static TheoryData<string> EffectRowNames => new(EffectRows.Select(static row => row.Name));

    public static TheoryData<string> AbilityRowNames => new(AbilityRows.Select(static row => row.Name));

    /// <summary>Every event type an effect name may emit, from the rows of every kind with that name.</summary>
    private static readonly ImmutableDictionary<string, ImmutableHashSet<string>> EmitsByEffectName = EffectRows
        .GroupBy(static row => GameState.EffectName(row.Effect), StringComparer.Ordinal)
        .ToImmutableDictionary(
            static group => group.Key,
            static group => group.SelectMany(static row => InteractionSignatures.Of(row.Effect).Emits).ToImmutableHashSet(StringComparer.Ordinal),
            StringComparer.Ordinal);

    [Fact]
    public void EveryEffectAndAbilityKindHasADeclaredSignature()
    {
        var sampled = EffectRows.Select(static row => row.Effect.GetType()).Concat(AbilityRows.Select(static row => row.Ability.GetType())).ToHashSet();
        var kinds = SealedKinds(typeof(CapabilityEffect)).Concat(SealedKinds(typeof(CapabilityAbility))).ToArray();

        var unsampled = kinds.Where(kind => !sampled.Contains(kind)).Select(static kind => kind.Name).ToArray();
        Assert.True(unsampled.Length == 0, "Kinds with no row in the signature table: " + string.Join(", ", unsampled));
        foreach (var (_, effect, _, _) in EffectRows)
        {
            _ = InteractionSignatures.Of(effect);
        }

        foreach (var (_, ability, _, _) in AbilityRows)
        {
            _ = InteractionSignatures.Of(ability);
        }

        Assert.Equal(27, SealedKinds(typeof(CapabilityEffect)).Count());
        Assert.Equal(4, SealedKinds(typeof(CapabilityAbility)).Count());
    }

    [Theory]
    [MemberData(nameof(EffectRowNames))]
    public void AnEffectKindHasItsDeclaredSignature(string name)
    {
        var row = EffectRows.Single(row => row.Name == name);

        var signature = InteractionSignatures.Of(row.Effect);

        Assert.Equal(row.Entries, signature.Entries);
        Assert.Equal(row.Emits, signature.Emits);
        Assert.Equal(signature, InteractionSignatures.Of(row.Effect));
    }

    /// <summary>
    /// A cause names an effect by name, so the walk property and the reachability test pool every
    /// row with that name. Requiring those rows to emit the same types keeps the emits fixed per
    /// kind and stops one row hiding a gap in another.
    /// </summary>
    [Fact]
    public void EveryRowSharingAnEffectNameEmitsTheSameTypes()
    {
        var differing = EffectRows
            .GroupBy(static row => GameState.EffectName(row.Effect), StringComparer.Ordinal)
            .Where(static group => group.Select(static row => string.Join(",", InteractionSignatures.Of(row.Effect).Emits)).Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(static group => group.Key + " (" + string.Join(", ", group.Select(static row => row.Name)) + ")")
            .ToArray();

        Assert.True(differing.Length == 0, "Effect names whose rows emit different types: " + string.Join("; ", differing));
    }

    [Theory]
    [MemberData(nameof(AbilityRowNames))]
    public void AnAbilityKindHasItsOwnEntriesAndTheUnionOfItsEffects(string name)
    {
        var row = AbilityRows.Single(row => row.Name == name);

        var signature = InteractionSignatures.Of(row.Ability);

        Assert.Equal(row.Entries, signature.Entries);
        Assert.Equal(row.Emits, signature.Emits);
    }

    [Fact]
    public void AnUnmodeledKeywordHasNoInteraction()
    {
        var signature = InteractionSignatures.Of(new KeywordAbility("trample"));

        Assert.Empty(signature.Entries);
        Assert.Empty(signature.Emits);
    }

    [Fact]
    public void BookkeepingTypesAreCatalogMembersNoSignatureLists()
    {
        Assert.Equal(
            [GameEventTypes.CapabilityEffectApplied, GameEventTypes.CapabilityEffectDeferred, GameEventTypes.ManaAbilityEffectApplied, GameEventTypes.TriggeredAbilityPutOnStack],
            InteractionSignatures.BookkeepingTypes);
        Assert.All(InteractionSignatures.BookkeepingTypes, static type => Assert.Contains(type, GameEventTypes.All));
        var listed = EffectRows.SelectMany(static row => InteractionSignatures.Of(row.Effect).Emits)
            .Concat(AbilityRows.SelectMany(static row => InteractionSignatures.Of(row.Ability).Emits))
            .ToHashSet(StringComparer.Ordinal);
        Assert.All(listed, static type => Assert.Contains(type, GameEventTypes.All));
        Assert.DoesNotContain(listed, static type => InteractionSignatures.BookkeepingTypes.Contains(type));
    }

    [Theory]
    [Rule("700.1")]
    [MemberData(nameof(DeterminismWalks.Seeds), MemberType = typeof(DeterminismWalks))]
    public void EveryWalkEventCausedByAnEffectHasATypeItsKindEmits(int seed)
    {
        var violations = Violations(DeterminismWalks.Trace(seed).Walk.Final);

        Assert.True(violations.IsEmpty, $"seed {seed}: " + string.Join("; ", violations));
    }

    [Fact]
    [Rule("700.1")]
    public void EveryScenarioEventCausedByAnEffectHasATypeItsKindEmits()
    {
        var violations = Scenarios().SelectMany(static game => Violations(game)).ToImmutableArray();

        Assert.True(violations.IsEmpty, string.Join("; ", violations));
    }

    [Fact]
    public void EveryEmittedTypeIsProducedByAnApplicationOfItsKind()
    {
        var observed = new HashSet<(string Source, string Type)>();
        foreach (var game in Scenarios().Concat(Enumerable.Range(1, DeterminismWalks.SeedCount).Select(static seed => DeterminismWalks.Trace(seed).Walk.Final)))
        {
            foreach (var gameEvent in game.Events)
            {
                if (gameEvent.Cause.Effect is { } effect)
                {
                    observed.Add((effect, gameEvent.Type));
                }
                else if (gameEvent.Cause.Kind == EventCauseKind.ManaAbility)
                {
                    observed.Add((ManaAbilitySource, gameEvent.Type));
                }
            }
        }

        var unreached = new List<string>();
        foreach (var (name, effect, _, _) in EffectRows)
        {
            var source = GameState.EffectName(effect);
            unreached.AddRange(InteractionSignatures.Of(effect).Emits.Where(type => !observed.Contains((source, type))).Select(type => $"{name}: {type}"));
        }

        foreach (var (name, ability, _, _) in AbilityRows)
        {
            var sources = AbilityEffects(ability).Select(GameState.EffectName).Append(ManaAbilitySource).ToArray();
            unreached.AddRange(InteractionSignatures.Of(ability).Emits
                .Where(type => !sources.Any(source => observed.Contains((source, type))))
                .Select(type => $"{name}: {type}"));
        }

        Assert.True(unreached.Count == 0, "Emitted types no application of the kind produced: " + string.Join(", ", unreached));
    }

    private const string ManaAbilitySource = "(mana ability)";

    private static IEnumerable<Type> SealedKinds(Type root) =>
        root.Assembly.GetTypes().Where(type => type.IsSealed && type.IsSubclassOf(root));

    private static ImmutableArray<CapabilityEffect> AbilityEffects(CapabilityAbility ability) => ability switch
    {
        ManaAbility mana => mana.Effects,
        ActivatedAbility activated => activated.Effects,
        TriggeredAbility triggered => [triggered.Effect],
        _ => [],
    };

    /// <summary>Every event whose cause names an effect kind and whose type that kind does not emit.</summary>
    private static ImmutableArray<string> Violations(GameState game) =>
    [
        .. game.Events
            .Where(static gameEvent => gameEvent.Cause.Effect is not null && !InteractionSignatures.BookkeepingTypes.Contains(gameEvent.Type))
            .Where(static gameEvent => !EmitsByEffectName.TryGetValue(gameEvent.Cause.Effect!, out var emits) || !emits.Contains(gameEvent.Type))
            .Select(static gameEvent => $"{gameEvent.Type} caused by {gameEvent.Cause.Effect}"),
    ];

    /// <summary>
    /// Applications of the kinds whose emitted types the seeded walks do not all reach: a revealed
    /// and a paid land entry, a static untap, a failed draw, a mana ability's damage, mass damage, a
    /// sweeper that gains life, and each targeted spell effect.
    /// </summary>
    private static IEnumerable<GameState> Scenarios()
    {
        // A land entry paid with life, and one revealed.
        var fountain = ManaTestGames.Snapshot(
            "Hallowed Fountain",
            "({T}: Add {W} or {U}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped.",
            "Land — Plains Island",
            subtypes: ["Plains", "Island"]);
        var game = LandPlayTests.InHand(ManaTestGames.DerivedBundle(fountain), "seed-signature-pay-life", "hallowed-fountain");
        yield return AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0", ("pay_life", true)));

        var snarl = ManaTestGames.Snapshot(
            "Vineglimmer Snarl",
            "As this land enters, you may reveal a Forest or Island card from your hand. If you don't, this land enters tapped.\n{T}: Add {G} or {U}.");
        game = LandPlayTests.InHand(ManaTestGames.BasicsAnd(snarl), "seed-signature-reveal", "vineglimmer-snarl", "island");
        yield return AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0", ("reveal_card_id", "p1:hand:1")));

        // A mana ability that damages its controller.
        game = TestGames.WithZone(
            ManaTestGames.MainPhase(seed: "seed-signature-pain"),
            "p1",
            Zone.Battlefield,
            TestCards.Card("pain-source", "Pain Source", ManaTestGames.Permanent([PainTap])));
        yield return AssertSuccess(ApplyLegal(game, "p1", "activate_mana:p1:battlefield:0:0", ("color", "B")));

        // A static untap during another player's untap step.
        game = TestGames.CompleteSetup(TestGames.New("seed-signature-static-untap"));
        game = WithBattlefield(
            game,
            "p1",
            [
                TestCards.Card("clock", "Clock", new ObjectCharacteristics
                {
                    CardTypes = ["Artifact"],
                    Effects = [new StaticUntapEffect("controller_artifacts", "each_other_player_untap_step")],
                }),
            ],
            static card => card with { Tapped = true });
        yield return TestGames.PassPriorityRound(AtStep(game, TurnPhase.Ending, TurnStep.EndStep));

        // A draw from an empty library.
        game = Effects.MainPhase("seed-signature-empty-draw", Effects.Seats(Effects.Copies("blank", 8)));
        game = Effects.WithHand(game, "p1", Effects.Card("divination", Effects.SpellWith("Sorcery", new DrawCardsEffect(2, false, "controller", null))));
        yield return Effects.CastAndResolve(game, "p1:hand:0");

        // Mass damage and a sweeper that gains life, each against two creatures.
        yield return AgainstCreatures("seed-signature-mass-damage", new DynamicDamageEffect("creatures_on_battlefield", "all_creatures"), null);
        yield return AgainstCreatures("seed-signature-sweeper", new DestroyAllCreaturesEffect("all_creatures", 1, null), null);

        // Targeted effects: damage, destroy, exile with life gain, a draw, and a life loss.
        yield return AgainstCreatures("seed-signature-damage", new DamageEffect(3, "any_target", null), Effects.ObjectTarget("p2:battlefield:0"));
        yield return AgainstCreatures("seed-signature-face", new DamageEffect(3, "any_target", null), Effects.PlayerTarget("p2"));
        yield return AgainstCreatures("seed-signature-destroy", new DestroyEffect("creature"), Effects.ObjectTarget("p2:battlefield:0"));
        yield return AgainstCreatures("seed-signature-exile", new ExileEffect("creature", "power"), Effects.ObjectTarget("p2:battlefield:0"));
        yield return AgainstCreatures("seed-signature-lose-life", new LoseLifeEffect(2, "controller"), null);
    }

    /// <summary>A spell cast by p1 and resolved while p1 and p2 each control a creature and p1's library holds cards.</summary>
    private static GameState AgainstCreatures(string seed, CapabilityEffect effect, Target? target)
    {
        var game = Effects.MainPhase(
            seed,
            [
                Effects.Seat("p1", Effects.Copies("blank", 8), battlefield: [Effects.Card("own-bear", Effects.Creature(2, 2))]),
                Effects.Seat("p2", battlefield: [Effects.Card("bear", Effects.Creature(2, 2))]),
                Effects.Seat("p3"),
                Effects.Seat("p4"),
            ]);
        game = Effects.WithHand(game, "p1", Effects.Card("spell", Effects.SpellWith("Instant", effect)));
        return Effects.CastAndResolve(game, "p1:hand:0", target);
    }
}
