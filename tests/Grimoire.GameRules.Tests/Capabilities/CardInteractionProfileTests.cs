using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Properties.Determinism;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Capabilities.InteractionCategory;
using static Grimoire.GameRules.Capabilities.InteractionSubject;
using static Grimoire.GameRules.Tests.Capabilities.CapabilityTestSupport;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Capabilities;

/// <summary>
/// Card interaction profiles over curated cards from every provider family, plus a basic land, a
/// fetch land, a card with unknown card types, and an unsupported card.
/// </summary>
public sealed class CardInteractionProfileTests
{
    private const string Activated = GameEventTypes.ManaAbilityActivated;
    private const string Moved = GameEventTypes.ObjectZoneChanged;

    /// <summary>Every curated card: its snapshot, its expected counts, and its expected emitted types.</summary>
    private static readonly ImmutableArray<(CatalogCardSnapshot Snapshot, ImmutableArray<(InteractionCategory, InteractionSubject, long)> Entries, ImmutableArray<string> Emits)> Curated =
    [
        // Hand-authored initial capabilities. Sol Ring's snapshot records no card types.
        (Snapshot("murder", "Murder"), [(Removal, Chosen, 1)], [Moved]),
        (Snapshot("bolt", "Lightning Bolt"), [(LifeLoss, Chosen, 1), (Removal, Chosen, 1)], [GameEventTypes.DamageDealt, GameEventTypes.LifeLost]),
        (Snapshot("counterspell", "Counterspell"), [(Disruption, Chosen, 1)], [Moved]),
        (Snapshot("sol-ring", "Sol Ring"), [(InteractionCategory.ManaProduction, Controller, 1)], [Activated]),

        // Selected mana sources.
        (
            Card("thought-vessel", "Thought Vessel", "Artifact", ["Artifact"], "You have no maximum hand size.\n{T}: Add {C}.", ["{2}"]),
            [(InteractionCategory.ManaProduction, Controller, 1), (Ramp, Controller, 1)],
            [Activated]
        ),
        (
            Card("elvish-mystic", "Elvish Mystic", "Creature - Elf Druid", ["Creature"], "{T}: Add {G}.", ["{G}"], ["Elf", "Druid"], power: "1", toughness: "1"),
            [(InteractionCategory.ManaProduction, Controller, 1), (Ramp, Controller, 1)],
            [Activated]
        ),
        (
            Card("llanowar-wastes", "Llanowar Wastes", "Land", ["Land"], "{T}: Add {C}.\n{T}: Add {B} or {G}. This land deals 1 damage to you."),
            [(LifeLoss, Controller, 1), (InteractionCategory.ManaProduction, Controller, 2)],
            [GameEventTypes.DamageDealt, GameEventTypes.LifeLost, Activated]
        ),
        (
            Card("bojuka-bog", "Bojuka Bog", "Land", ["Land"], "This land enters tapped.\nWhen this land enters, exile target player's graveyard.\n{T}: Add {B}."),
            [(GraveyardHate, Chosen, 1), (InteractionCategory.ManaProduction, Controller, 1)],
            [Activated, Moved]
        ),
        (
            Card(
                "hallowed-fountain",
                "Hallowed Fountain",
                "Land — Plains Island",
                ["Land"],
                "({T}: Add {W} or {U}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped.",
                subtypes: ["Plains", "Island"]),
            [(InteractionCategory.ManaProduction, Controller, 1)],
            [GameEventTypes.LifePaid, Activated]
        ),

        // Land searches: a creature that searches is ramp, a fetch land is not.
        (
            Card(
                "sakura-tribe-elder",
                "Sakura-Tribe Elder",
                "Creature — Snake Shaman",
                ["Creature"],
                "Sacrifice this creature: Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle.",
                ["{1}{G}"],
                ["Snake", "Shaman"],
                power: "1",
                toughness: "1"),
            [(LandSearch, Controller, 1), (Ramp, Controller, 1)],
            [Moved]
        ),
        (
            Card(
                "terramorphic-expanse",
                "Terramorphic Expanse",
                "Land",
                ["Land"],
                "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle."),
            [(LandSearch, Controller, 1)],
            [Moved]
        ),
        (
            Card("natures-lore", "Nature's Lore", "Sorcery", ["Sorcery"], "Search your library for a Forest card, put that card onto the battlefield, then shuffle.", ["{1}{G}"]),
            [(LandSearch, Controller, 1), (Ramp, Controller, 1)],
            [Moved]
        ),

        // Spells.
        (
            Card("nights-whisper", "Night's Whisper", "Sorcery", ["Sorcery"], "You draw two cards and lose 2 life.", ["{1}{B}"]),
            [(CardAdvantage, Controller, 1), (LifeLoss, Controller, 1)],
            [GameEventTypes.CardDrawn, GameEventTypes.DrawEffectFailed, GameEventTypes.LifeLost]
        ),
        (
            Card(
                "chain-reaction",
                "Chain Reaction",
                "Sorcery",
                ["Sorcery"],
                "Chain Reaction deals X damage to each creature, where X is the number of creatures on the battlefield.",
                ["{2}{R}{R}"]),
            [(Removal, All, 1)],
            [GameEventTypes.DamageDealt]
        ),
        (
            Card("fumigate", "Fumigate", "Sorcery", ["Sorcery"], "Destroy all creatures. You gain 1 life for each creature destroyed this way.", ["{3}{W}{W}"]),
            [(LifeGain, Controller, 1), (Removal, All, 1)],
            [GameEventTypes.LifeGained, Moved]
        ),
        (
            Card("swords-to-plowshares", "Swords to Plowshares", "Instant", ["Instant"], "Exile target creature. Its controller gains life equal to its power.", ["{W}"]),
            [(LifeGain, Chosen, 1), (Removal, Chosen, 1)],
            [GameEventTypes.LifeGained, Moved]
        ),

        // Permanents with static, activated, triggered, and keyword abilities.
        (
            Card(
                "etherium-sculptor",
                "Etherium Sculptor",
                "Artifact Creature — Vedalken Artificer",
                ["Artifact", "Creature"],
                "Artifact spells you cast cost {1} less to cast.",
                ["{1}{U}"],
                ["Vedalken", "Artificer"],
                power: "1",
                toughness: "2"),
            [(CostReduction, Controller, 1)],
            []
        ),
        (
            Card("unwinding-clock", "Unwinding Clock", "Artifact", ["Artifact"], "Untap all artifacts you control during each other player's untap step.", ["{4}"]),
            [(Untap, Controller, 1)],
            [GameEventTypes.PermanentsUntapped]
        ),
        (Card("voltaic-key", "Voltaic Key", "Artifact", ["Artifact"], "{1}, {T}: Untap target artifact.", ["{1}"]), [(Untap, Chosen, 1)], []),
        (
            Card(
                "simple-flight",
                "Simple Flight",
                "Enchantment - Aura",
                ["Enchantment"],
                "Enchant creature\nEnchanted creature gets +1/+2 and has flying.",
                ["{1}{U}"],
                ["Aura"],
                ["Enchant"]),
            [(KeywordGrant, AttachedObject, 1), (StatModification, AttachedObject, 1)],
            []
        ),
        (
            Card("enter-draw-artifact", "Enter Draw Artifact", "Artifact", ["Artifact"], "When this artifact enters, draw a card.", ["{2}"]),
            [(CardAdvantage, Controller, 1)],
            [GameEventTypes.CardDrawn, GameEventTypes.DrawEffectFailed]
        ),
        (
            Snapshot("textless-creature", "Textless Creature") with
            {
                Layout = "normal",
                TypeLine = "Artifact Creature - Construct",
                CardTypes = ["Artifact", "Creature"],
                Subtypes = ["Construct"],
                ManaCosts = ["{0}"],
                Power = "1",
                Toughness = "1",
            },
            [],
            []
        ),
        (
            Card("flying-creature", "Flying Creature", "Creature - Griffin", ["Creature"], "Flying", ["{2}{W}"], ["Griffin"], ["Flying"], "2", "2"),
            [(Evasion, Self, 1)],
            []
        ),
    ];

    private static readonly CardCapability Forest = TestCards.BasicLandCapability("forest", "Forest", "G");

    private static readonly CatalogCardSnapshot Unsupported = Snapshot("unauthored", "Unauthored Card");

    private static readonly Lazy<CapabilityBundle> CuratedBundle = new(static () =>
    {
        var built = Build([.. Curated.Select(static row => row.Snapshot), Unsupported]);
        return FromCapabilities([.. built.CardsByOracleId.Values, Forest]);
    });

    public static TheoryData<string> CuratedIds => new(Curated.Select(static row => row.Snapshot.OracleCardId));

    [Theory]
    [MemberData(nameof(CuratedIds))]
    public void ACuratedCardHasItsExpectedProfile(string oracleCardId)
    {
        var (_, entries, emits) = Curated.Single(row => row.Snapshot.OracleCardId == oracleCardId);

        var profile = Assert.Single(InteractionProfiles.Build(CuratedBundle.Value), profile => profile.OracleCardId == oracleCardId);

        Assert.Equal(SupportStatus.Supported, profile.SupportStatus);
        Assert.Equal(entries.Select(static entry => new InteractionCount(entry.Item1, entry.Item2, entry.Item3)), profile.Entries);
        Assert.Equal(emits, profile.Emits);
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
        var profile = Assert.Single(InteractionProfiles.Build(CuratedBundle.Value), static profile => profile.OracleCardId == "unauthored");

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

    private static ManaAbility ManaAbilityOf(string color) => new(new ManaAbilityCost(true, null, null), [new ManaProduction(color, 1, null, null)], null, []);
}
