using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Compilation;
using Grimoire.GameRules.Tests.Engine.Mana;
using Grimoire.GameRules.Tests.Properties.Determinism;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Capabilities.InteractionCategory;
using static Grimoire.GameRules.Capabilities.InteractionSubject;
using static Grimoire.GameRules.Tests.Capabilities.CapabilityTestSupport;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Capabilities;

/// <summary>
/// Card interaction profiles over curated cards, one or more for each grammar production and
/// characteristic rule, plus an unsupported card. The bundle is built the way the server builds one,
/// through <see cref="CapabilityBundle.Compile"/> with a manifest that holds each card current at
/// tier covered.
/// </summary>
public sealed class CardInteractionProfileTests
{
    private const string Activated = GameEventTypes.ManaAbilityActivated;
    private const string Moved = GameEventTypes.ObjectZoneChanged;
    private const string Scry = "(Look at the top card of your library. You may put that card on the bottom.)";

    // Cards curated for more than one rule; declared before Curated, which reads them.
    private static readonly CatalogCardFacts WarRoom = Card("War Room", "Land", "", "{T}: Add {C}.\n{3}, {T}, Pay life equal to the number of colors in your commanders' color identity: Draw a card.");

    private static readonly CatalogCardFacts SolRing = Card("Sol Ring", "Artifact", "{1}", "{T}: Add {C}{C}.");

    private static readonly CatalogCardFacts SimpleFlight = Card("Simple Flight", "Enchantment — Aura", "{1}{U}", "Enchant creature\nEnchanted creature gets +1/+2 and has flying.", keywords: ["Enchant"]);

    private static readonly CatalogCardFacts HallowedFountain = Card("Hallowed Fountain", "Land — Plains Island", "", "({T}: Add {W} or {U}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped.");

    private static readonly CatalogCardFacts BojukaBog = Card("Bojuka Bog", "Land", "", "This land enters tapped.\nWhen this land enters, exile target player's graveyard.\n{T}: Add {B}.");

    private static readonly CatalogCardFacts Murder = Card("Murder", "Instant", "{1}{B}{B}", "Destroy target creature.");

    /// <summary>Every curated card: the rule it is curated for, its facts, its expected counts, and its expected emitted types.</summary>
    private static readonly ImmutableArray<(string Rule, CatalogCardFacts Facts, ImmutableArray<(InteractionCategory, InteractionSubject, long)> Entries, ImmutableArray<string> Emits)> Curated =
    [
        // Activated abilities.
        (
            OracleGrammar.ActivatedDraw,
            WarRoom,
            [(CardAdvantage, Controller, 1), (InteractionCategory.ManaProduction, Controller, 1)],
            [GameEventTypes.CardDrawn, GameEventTypes.DrawEffectFailed, Activated]
        ),
        (
            OracleGrammar.ActivatedFetch,
            Card("Flooded Strand", "Land", "", "{T}, Pay 1 life, Sacrifice this land: Search your library for a Plains or Island card, put it onto the battlefield, then shuffle."),
            [(LandSearch, Controller, 1)],
            [Moved]
        ),
        (OracleGrammar.ActivatedMana, SolRing, [(InteractionCategory.ManaProduction, Controller, 1), (Ramp, Controller, 1)], [Activated]),
        (OracleGrammar.ActivatedMana, Card("Elvish Mystic", "Creature — Elf Druid", "{G}", "{T}: Add {G}.", "1", "1"), [(InteractionCategory.ManaProduction, Controller, 1), (Ramp, Controller, 1)], [Activated]),
        (OracleGrammar.ActivatedManaLandCount, Card("Temple of the False God", "Land", "", "{T}: Add {C}{C}. Activate only if you control five or more lands."), [(InteractionCategory.ManaProduction, Controller, 1)], [Activated]),
        (OracleGrammar.ActivatedManaSelfDamage, Card("Llanowar Wastes", "Land", "", "{T}: Add {C}.\n{T}: Add {B} or {G}. This land deals 1 damage to you."), [(LifeLoss, Controller, 1), (InteractionCategory.ManaProduction, Controller, 2)], [GameEventTypes.DamageDealt, GameEventTypes.LifeLost, Activated]),
        (OracleGrammar.ActivatedScry, Card("Quandrix Campus", "Land", "", $"This land enters tapped.\n{{T}}: Add {{G}} or {{U}}.\n{{4}}, {{T}}: Scry 1. {Scry}", keywords: ["Scry"]), [(CardSelection, Controller, 1), (InteractionCategory.ManaProduction, Controller, 1)], [Activated]),
        (
            OracleGrammar.ActivatedSearchBasicLand,
            Card("Sakura-Tribe Elder", "Creature — Snake Shaman", "{1}{G}", "Sacrifice this creature: Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle.", "1", "1"),
            [(LandSearch, Controller, 1), (Ramp, Controller, 1)],
            [Moved]
        ),
        (
            OracleGrammar.ActivatedSearchBasicLand,
            Card("Terramorphic Expanse", "Land", "", "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle."),
            [(LandSearch, Controller, 1)],
            [Moved]
        ),
        (OracleGrammar.ActivatedUntapArtifact, Card("Voltaic Key", "Artifact", "{1}", "{1}, {T}: Untap target artifact."), [(Untap, Chosen, 1)], []),

        // Keywords.
        (OracleGrammar.KeywordCycling, Card("Festering Thicket", "Land — Swamp Forest", "", "({T}: Add {B} or {G}.)\nThis land enters tapped.\nCycling {2} ({2}, Discard this card: Draw a card.)", keywords: ["Cycling"]), [(CardAdvantage, Controller, 1), (InteractionCategory.ManaProduction, Controller, 1)], [GameEventTypes.CardDrawn, GameEventTypes.DrawEffectFailed, Activated]),
        (OracleGrammar.EnchantCreature, SimpleFlight, [(KeywordGrant, AttachedObject, 1), (StatModification, AttachedObject, 1)], []),
        (OracleGrammar.KeywordList, Card("Flying Creature", "Creature — Griffin", "{2}{W}", "Flying", "2", "2", ["Flying"]), [(Evasion, Self, 1)], []),

        // Spells.
        (OracleGrammar.CounterTargetSpell, Card("Counterspell", "Instant", "{U}{U}", "Counter target spell."), [(Disruption, Chosen, 1)], [Moved]),
        (OracleGrammar.DamageAnyTarget, Card("Lightning Bolt", "Instant", "{R}", "Lightning Bolt deals 3 damage to any target."), [(LifeLoss, Chosen, 1), (Removal, Chosen, 1)], [GameEventTypes.DamageDealt, GameEventTypes.LifeLost]),
        (
            OracleGrammar.DamageEachCreatureByCount,
            Card("Chain Reaction", "Sorcery", "{2}{R}{R}", "Chain Reaction deals X damage to each creature, where X is the number of creatures on the battlefield."),
            [(Removal, All, 1)],
            [GameEventTypes.DamageDealt]
        ),
        (OracleGrammar.DestroyAllCreaturesGainLife, Card("Fumigate", "Sorcery", "{3}{W}{W}", "Destroy all creatures. You gain 1 life for each creature destroyed this way."), [(LifeGain, Controller, 1), (Removal, All, 1)], [GameEventTypes.LifeGained, Moved]),
        (OracleGrammar.DestroyAllCreatures, Card("Day of Judgment", "Sorcery", "{2}{W}{W}", "Destroy all creatures."), [(Removal, All, 1)], [GameEventTypes.LifeGained, Moved]),
        (OracleGrammar.DestroyTargetLoseLife, Card("Infernal Grasp", "Instant", "{1}{B}", "Destroy target creature. You lose 2 life."), [(LifeLoss, Controller, 1), (Removal, Chosen, 1)], [GameEventTypes.LifeLost, Moved]),
        (OracleGrammar.DestroyTarget, Murder, [(Removal, Chosen, 1)], [Moved]),
        (OracleGrammar.DestroyUnenchantedCreatures, Card("Winds of Rath", "Sorcery", "{3}{W}{W}", "Destroy all creatures that aren't enchanted. They can't be regenerated."), [(Removal, All, 1)], [GameEventTypes.LifeGained, Moved]),
        (OracleGrammar.SpellDrawLoseLife, Card("Night's Whisper", "Sorcery", "{1}{B}", "You draw two cards and lose 2 life."), [(CardAdvantage, Controller, 1), (LifeLoss, Controller, 1)], [GameEventTypes.CardDrawn, GameEventTypes.DrawEffectFailed, GameEventTypes.LifeLost]),
        (OracleGrammar.SpellDraw, Card("Divination", "Sorcery", "{2}{U}", "Draw two cards."), [(CardAdvantage, Controller, 1)], [GameEventTypes.CardDrawn, GameEventTypes.DrawEffectFailed]),
        (OracleGrammar.ExileCreatureControllerGainsLife, Card("Swords to Plowshares", "Instant", "{W}", "Exile target creature. Its controller gains life equal to its power."), [(LifeGain, Chosen, 1), (Removal, Chosen, 1)], [GameEventTypes.LifeGained, Moved]),
        (OracleGrammar.ExileTargetLoseLife, Card("Anguished Unmaking", "Instant", "{1}{W}{B}", "Exile target nonland permanent. You lose 3 life."), [(LifeLoss, Controller, 1), (Removal, Chosen, 1)], [GameEventTypes.LifeGained, GameEventTypes.LifeLost, Moved]),
        (OracleGrammar.ExileTarget, Card("Utter End", "Instant", "{2}{W}{B}", "Exile target nonland permanent."), [(Removal, Chosen, 1)], [GameEventTypes.LifeGained, Moved]),
        (OracleGrammar.SearchLandSubtype, Card("Nature's Lore", "Sorcery", "{1}{G}", "Search your library for a Forest card, put that card onto the battlefield, then shuffle."), [(LandSearch, Controller, 1), (Ramp, Controller, 1)], [Moved]),
        (OracleGrammar.TargetPlayerDrawsX, Card("Stroke of Genius", "Instant", "{X}{2}{U}", "Target player draws X cards."), [(CardAdvantage, Chosen, 1)], [GameEventTypes.CardDrawn, GameEventTypes.DrawEffectFailed]),
        (OracleGrammar.YouAndTargetOpponentDraw, Card("Secret Rendezvous", "Sorcery", "{1}{W}{W}", "You and target opponent each draw three cards."), [(CardAdvantage, Chosen, 1), (CardAdvantage, Controller, 1)], [GameEventTypes.CardDrawn, GameEventTypes.DrawEffectFailed]),

        // Static abilities.
        (OracleGrammar.CostReduction, Card("Etherium Sculptor", "Artifact Creature — Vedalken Artificer", "{1}{U}", "Artifact spells you cast cost {1} less to cast.", "1", "2"), [(CostReduction, Controller, 1)], []),
        (OracleGrammar.EnchantedCreatureModifier, SimpleFlight, [(KeywordGrant, AttachedObject, 1), (StatModification, AttachedObject, 1)], []),
        (
            OracleGrammar.EntersPayLifeOrTapped,
            HallowedFountain,
            [(InteractionCategory.ManaProduction, Controller, 1)],
            [GameEventTypes.LifePaid, Activated]
        ),
        (
            OracleGrammar.EntersRevealOrTapped,
            Card("Shineshadow Snarl", "Land", "", "As this land enters, you may reveal a Plains or Swamp card from your hand. If you don't, this land enters tapped.\n{T}: Add {W} or {B}."),
            [(InteractionCategory.ManaProduction, Controller, 1)],
            [GameEventTypes.CardRevealed, Activated]
        ),
        (
            OracleGrammar.EntersTappedUnlessBasicLands,
            Card("Sodden Verdure", "Land — Forest Island", "", "({T}: Add {G} or {U}.)\nThis land enters tapped unless you control two or more basic lands."),
            [(InteractionCategory.ManaProduction, Controller, 1)],
            [Activated]
        ),
        (OracleGrammar.EntersTappedUnlessControlSubtype, Card("Hinterland Harbor", "Land", "", "This land enters tapped unless you control a Forest or an Island.\n{T}: Add {G} or {U}."), [(InteractionCategory.ManaProduction, Controller, 1)], [Activated]),
        (
            OracleGrammar.EntersTappedUnlessOpponentsLands,
            Card("Turbulent Steppe", "Land — Mountain Plains", "", "({T}: Add {R} or {W}.)\nThis land enters tapped unless your opponents control eight or more lands."),
            [(InteractionCategory.ManaProduction, Controller, 1)],
            [Activated]
        ),
        (OracleGrammar.EntersTappedUnlessOtherLands, Card("Stormcarved Coast", "Land", "", "This land enters tapped unless you control two or more other lands.\n{T}: Add {U} or {R}."), [(InteractionCategory.ManaProduction, Controller, 1)], [Activated]),
        (OracleGrammar.EntersTapped, BojukaBog, [(GraveyardHate, Chosen, 1), (InteractionCategory.ManaProduction, Controller, 1)], [Activated, Moved]),
        (OracleGrammar.NoMaximumHandSize, Card("Thought Vessel", "Artifact", "{2}", "You have no maximum hand size.\n{T}: Add {C}."), [(InteractionCategory.ManaProduction, Controller, 1), (Ramp, Controller, 1)], [Activated]),
        (OracleGrammar.UntapArtifactsEachUntap, Card("Unwinding Clock", "Artifact", "{4}", "Untap all artifacts you control during each other player's untap step."), [(Untap, Controller, 1)], [GameEventTypes.PermanentsUntapped]),

        // Triggered abilities.
        (OracleGrammar.SelfEntersDraw, Card("Enter Draw Artifact", "Artifact", "{2}", "When this artifact enters, draw a card."), [(CardAdvantage, Controller, 1)], [GameEventTypes.CardDrawn, GameEventTypes.DrawEffectFailed]),
        (OracleGrammar.SelfEntersExileGraveyard, BojukaBog, [(GraveyardHate, Chosen, 1), (InteractionCategory.ManaProduction, Controller, 1)], [Activated, Moved]),
        (OracleGrammar.SelfEntersScry, Card("Temple of Mystery", "Land", "", $"This land enters tapped.\nWhen this land enters, scry 1. {Scry}\n{{T}}: Add {{G}} or {{U}}.", keywords: ["Scry"]), [(CardSelection, Controller, 1), (InteractionCategory.ManaProduction, Controller, 1)], [Activated]),

        // Characteristic rules.
        (OracleGrammar.BasicLandMana, Card("Forest", "Basic Land — Forest", "", "({T}: Add {G}.)"), [(InteractionCategory.ManaProduction, Controller, 1)], [Activated]),
        (OracleGrammar.CreatureStats, Card("Textless Creature", "Artifact Creature — Construct", "{0}", "", "1", "1"), [], []),
        (OracleGrammar.LegendaryPermanent, Card("Textless Legend", "Legendary Creature — Dog", "{W}", "", "2", "2"), [], []),
        (OracleGrammar.LandCard, WarRoom, [(CardAdvantage, Controller, 1), (InteractionCategory.ManaProduction, Controller, 1)], [GameEventTypes.CardDrawn, GameEventTypes.DrawEffectFailed, Activated]),
        (
            OracleGrammar.LandTypeMana,
            HallowedFountain,
            [(InteractionCategory.ManaProduction, Controller, 1)],
            [GameEventTypes.LifePaid, Activated]
        ),
        (OracleGrammar.PermanentCard, SolRing, [(InteractionCategory.ManaProduction, Controller, 1), (Ramp, Controller, 1)], [Activated]),
        (OracleGrammar.SpellCard, Murder, [(Removal, Chosen, 1)], [Moved]),
    ];

    /// <summary>A card whose second line no production reads, so it compiles Partial and stays unsupported.</summary>
    private static readonly CatalogCardFacts Unsupported = Card("Unauthored Card", "Creature — Human", "{1}{U}", "Flying\nWhen this creature enters, target player mills two cards.", "1", "1", ["Flying"]);

    private static readonly Lazy<CapabilityBundle> CuratedBundle = new(static () =>
        CompiledTestCards.Compile(SupportTiers.Covered, [.. Curated.Select(static row => row.Facts).DistinctBy(static facts => facts.OracleCardId), Unsupported]));

    public static TheoryData<string, string> CuratedRows => new(Curated.Select(static row => (row.Rule, row.Facts.OracleCardId)));

    [Theory]
    [MemberData(nameof(CuratedRows))]
    public void ACuratedCardHasItsExpectedProfile(string rule, string oracleCardId)
    {
        var (_, _, entries, emits) = Curated.Single(row => row.Rule == rule && row.Facts.OracleCardId == oracleCardId);

        var profile = Assert.Single(InteractionProfiles.Build(CuratedBundle.Value), profile => profile.OracleCardId == oracleCardId);

        Assert.Equal(SupportStatus.Supported, profile.SupportStatus);
        Assert.Equal(entries.Select(static entry => new InteractionCount(entry.Item1, entry.Item2, entry.Item3)), profile.Entries);
        Assert.Equal(emits, profile.Emits);
    }

    [Theory]
    [MemberData(nameof(CuratedRows))]
    public void ACuratedCardIsReadByTheRuleItIsCuratedFor(string rule, string oracleCardId)
    {
        var compiled = OracleCompiler.Compile(Curated.First(row => row.Facts.OracleCardId == oracleCardId).Facts);

        Assert.Equal(CompilationOutcome.Complete, compiled.Outcome);
        Assert.Contains(rule, compiled.Faces.SelectMany(static face => face.Nodes).Select(static node => node.Rule).Concat(compiled.Rules.Select(static application => application.Rule)));
    }

    [Fact]
    public void EveryProductionAndCharacteristicRuleHasACuratedCard()
    {
        var curated = Curated.Select(static row => row.Rule).ToHashSet(StringComparer.Ordinal);

        var uncurated = OracleGrammar.Starter.Productions.Concat(OracleGrammar.Starter.CharacteristicRules).Select(static rule => rule.Id).Where(id => !curated.Contains(id));

        Assert.True(!uncurated.Any(), "Rules with no curated card: " + string.Join(", ", uncurated));
    }

    [Fact]
    public void ABasicLandMakesManaWithoutRamp()
    {
        var profile = Assert.Single(InteractionProfiles.Build(CuratedBundle.Value), static profile => profile.OracleCardId == "forest");

        Assert.Equal([new InteractionCount(InteractionCategory.ManaProduction, Controller, 1)], profile.Entries);
        Assert.Equal([Activated], profile.Emits);
    }

    [Fact]
    public void AnUnsupportedCardHasAnEmptyProfileThatNamesIt()
    {
        var profile = Assert.Single(InteractionProfiles.Build(CuratedBundle.Value), static profile => profile.OracleCardId == "unauthored-card");

        Assert.Equal(SupportStatus.Unsupported, profile.SupportStatus);
        Assert.Empty(profile.Entries);
        Assert.Empty(profile.Emits);
    }

    [Fact]
    public void AnUnsupportedCardWithExecutableRecordsStillHasNoEntries()
    {
        var card = Supported("leftover", abilities: [ManaAbilityOf("C")]) with { SupportStatus = SupportStatus.Unsupported };

        var profile = InteractionProfiles.Profile(card);

        Assert.Equal((SupportStatus.Unsupported, 0, 0), (profile.SupportStatus, profile.Entries.Length, profile.Emits.Length));
    }

    [Fact]
    public void ProfilesAreInOrdinalCardOrderAndEqualOnASecondBuild()
    {
        var bundle = CuratedBundle.Value;
        var digest = CanonicalHash.OfRecord(CanonicalHash.BundleTag, bundle);

        var first = InteractionProfiles.Build(bundle);
        var second = InteractionProfiles.Build(bundle);

        Assert.Equal(bundle.CardsByOracleId.Keys.Order(StringComparer.Ordinal), first.Select(static profile => profile.OracleCardId));
        Assert.Equal(first, second);
        Assert.Equal(first.Select(static profile => profile.GetHashCode()), second.Select(static profile => profile.GetHashCode()));
        Assert.Equal(digest, CanonicalHash.OfRecord(CanonicalHash.BundleTag, bundle));
    }

    [Fact]
    public void EntriesAreOrderedByCategoryNameThenSubjectName()
    {
        var card = Supported(
            "ordered",
            effects: [new DestroyAllCreaturesEffect("all_creatures", 1, null), new ExileEffect("creature", "power"), new LoseLifeEffect(1, "controller")]);

        var profile = InteractionProfiles.Profile(card);

        Assert.Equal(
            [
                new InteractionCount(LifeGain, Chosen, 1),
                new InteractionCount(LifeGain, Controller, 1),
                new InteractionCount(LifeLoss, Controller, 1),
                new InteractionCount(Removal, All, 1),
                new InteractionCount(Removal, Chosen, 1),
            ],
            profile.Entries);
    }

    [Fact]
    public void AnEffectInsideAnAbilityIsCountedOnce()
    {
        var card = Supported(
            "twice-drawing",
            abilities: [new TriggeredAbility("enters_battlefield", "self", new DrawCardsEffect(1, false, "controller", null))],
            effects: [new DrawCardsEffect(1, false, "controller", null)]);

        var profile = InteractionProfiles.Profile(card);

        Assert.Equal([new InteractionCount(CardAdvantage, Controller, 2)], profile.Entries);
    }

    [Fact]
    public void ACardWithTwoManaAbilitiesHasOneRampEntry()
    {
        var card = Supported("two-mana-abilities", abilities: [ManaAbilityOf("G"), ManaAbilityOf("U")]) with { CardTypes = ["Artifact"] };

        var profile = InteractionProfiles.Profile(card);

        Assert.Equal([new InteractionCount(InteractionCategory.ManaProduction, Controller, 2), new InteractionCount(Ramp, Controller, 1)], profile.Entries);
    }

    [Fact]
    public void BuildingProfilesDoesNotAffectAGameInProgress()
    {
        var game = DeterminismWalks.Trace(1).States[10];
        var bundle = Assert.IsType<CapabilityBundle>(game.SnapshotBundle.Capabilities);
        var hash = game.StateHash;
        var actions = game.Players.Keys.Select(playerId => LegalActionIds(game, playerId)).ToArray();
        var digest = game.SnapshotBundle.Digest();

        _ = InteractionProfiles.Build(bundle);

        Assert.Equal(hash, game.StateHash);
        Assert.Equal(actions, game.Players.Keys.Select(playerId => LegalActionIds(game, playerId)));
        Assert.Equal(digest, game.SnapshotBundle.Digest());
    }

    [Fact]
    public void EveryCategoryAndSubjectIsProduced()
    {
        var produced = InteractionProfiles.Build(CuratedBundle.Value)
            .SelectMany(static profile => profile.Entries)
            .Select(static count => (count.Category, count.Subject))
            .Concat(InteractionSignatureTests.EffectRows.SelectMany(static row => InteractionSignatures.Of(row.Effect).Entries).Select(static entry => (entry.Category, entry.Subject)))
            .Concat(InteractionSignatureTests.AbilityRows.SelectMany(static row => InteractionSignatures.Of(row.Ability).Entries).Select(static entry => (entry.Category, entry.Subject)))
            .ToImmutableArray();

        var categories = Enum.GetValues<InteractionCategory>().Where(category => !produced.Any(pair => pair.Category == category)).ToArray();
        var subjects = Enum.GetValues<InteractionSubject>().Where(subject => !produced.Any(pair => pair.Subject == subject)).ToArray();
        Assert.True(categories.Length == 0, "InteractionCategory members no signature or profile rule produced: " + string.Join(", ", categories));
        Assert.True(subjects.Length == 0, "InteractionSubject members no signature or profile rule produced: " + string.Join(", ", subjects));
    }

    /// <summary>A single-faced card's facts under an id derived from its name.</summary>
    private static CatalogCardFacts Card(
        string name,
        string typeLine,
        string manaCost,
        string oracleText,
        string? power = null,
        string? toughness = null,
        ImmutableArray<string> keywords = default) => new()
        {
            OracleCardId = ManaTestGames.Slug(name),
            Name = name,
            Layout = "normal",
            PayloadName = name,
            PayloadTypeLine = typeLine,
            PayloadManaCost = manaCost,
            OracleText = oracleText,
            Power = power,
            Toughness = toughness,
            Keywords = keywords.IsDefault ? [] : keywords,
        };

    private static ManaAbility ManaAbilityOf(string color) => new(new ManaAbilityCost(true, null, null), [new ManaProduction(color, 1, null, null)], null, []);
}
