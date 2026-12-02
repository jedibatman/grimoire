using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using static Grimoire.Server.IntegrationTests.Playtesting.Adapter.PlaytestTableFixture;

namespace Grimoire.Server.IntegrationTests.Playtesting.Adapter;

/// <summary>
/// The deck and session fingerprints: their exact members, what changes them, and that input
/// order never does.
/// </summary>
public sealed class PlaytestAdapterFingerprintTests
{
    private static readonly PartnerTable Partners = new();

    private readonly PlaytestAdapter adapter = NewAdapter();

    [Fact]
    public void DeckFingerprintCoversExactlyTheFrozenMembers()
    {
        var deck = Partners.Deck;
        var tymna = deck.Commanders.Single(static row => row.Name == "Tymna the Weaver");
        var thrasios = deck.Commanders.Single(static row => row.Name == "Thrasios, Triton Hero");
        static RulesValue Row(PlaytestDeckEntry entry) => RulesValue.Map(
            ("oracle_card_id", entry.OracleCardId.ToString("D")),
            ("catalog_print_id", entry.CatalogPrintId is { } print ? (RulesValue)print.ToString("D") : RulesValue.Null),
            ("quantity", (long)entry.Quantity));

        var expected = CanonicalHash.Compute(
            "playtest-deck",
            RulesValue.Map(
                ("deck_id", deck.Id.ToString("D")),
                ("format", "commander"),
                ("updated_at", "2026-11-24T08:15:30Z"),
                ("commanders", RulesValue.List(
                    RulesValue.Map(
                        ("oracle_card_id", tymna.OracleCardId.ToString("D")),
                        ("catalog_print_id", tymna.CatalogPrintId!.Value.ToString("D")),
                        ("position", 0L),
                        ("role", "commander")),
                    RulesValue.Map(
                        ("oracle_card_id", thrasios.OracleCardId.ToString("D")),
                        ("catalog_print_id", RulesValue.Null),
                        ("position", 1L),
                        ("role", "partner")))),
                ("mainboard", RulesValue.List(Partners.MainboardInSortOrder.Select(Row)))));

        Assert.Equal(expected, adapter.DeckFingerprint(deck));
    }

    [Fact]
    public void UpdatedAtIsSecondPrecisionUtcText()
    {
        var local = new DateTimeOffset(2026, 11, 24, 3, 15, 30, 987, TimeSpan.FromHours(-5));

        Assert.Equal("2026-11-24T08:15:30Z", PlaytestAdapter.UpdatedAtText(local));
        Assert.Equal(
            adapter.DeckFingerprint(HumanDeck),
            adapter.DeckFingerprint(HumanDeck with { UpdatedAt = UpdatedAt.AddMilliseconds(999) }));
    }

    [Fact]
    public void EditsOutsideThePlaytestDeckKeepTheDeckFingerprint()
    {
        var expected = adapter.DeckFingerprint(HumanDeck);

        // Sideboard and maybeboard rows never reach PlaytestDeck; a zero-quantity row is dropped.
        Assert.Equal(expected, adapter.DeckFingerprint(HumanDeck with { Mainboard = [.. HumanDeck.Mainboard, Entry("Human Deck", SideboardOnly, 0)] }));
        Assert.Equal(expected, adapter.DeckFingerprint(HumanDeck with { Name = "Renamed" }));
        Assert.Equal(expected, adapter.DeckFingerprint(HumanDeck with
        {
            Mainboard = [.. HumanDeck.Mainboard.Select(static entry => entry with { Id = Guid.NewGuid() })],
            Commanders = [.. HumanDeck.Commanders.Select(static row => row with { Id = Guid.NewGuid(), InsertedAt = UpdatedAt.AddDays(-1) })],
        }));
    }

    [Fact]
    public void ContentAndMetadataChangesChangeTheDeckFingerprint()
    {
        var expected = adapter.DeckFingerprint(HumanDeck);
        var commander = HumanDeck.Commanders[0];
        var island = HumanDeck.Mainboard[0];
        var otherCommander = Facts("Other Commander", "Legendary Creature — Elf", "{G}", 1m);

        PlaytestDeck[] changed =
        [
            HumanDeck with { Commanders = [CommanderRow("Human Deck", otherCommander, 0)] },
            HumanDeck with { Commanders = [commander with { CatalogPrintId = null }] },
            HumanDeck with { Commanders = [commander with { Position = 1 }] },
            HumanDeck with { Commanders = [commander with { Role = "partner" }] },
            HumanDeck with { Mainboard = [island with { Quantity = 3 }, .. HumanDeck.Mainboard.Skip(1)] },
            HumanDeck with { Mainboard = [island with { CatalogPrintId = null }, .. HumanDeck.Mainboard.Skip(1)] },
            HumanDeck with { Mainboard = [.. HumanDeck.Mainboard, Entry("Human Deck", SideboardOnly, 1)] },
            HumanDeck with { Format = "brawl" },
            HumanDeck with { UpdatedAt = UpdatedAt.AddSeconds(1) },
            HumanDeck with { Id = Guid.NewGuid() },
        ];

        var fingerprints = changed.Select(adapter.DeckFingerprint).ToList();

        Assert.DoesNotContain(expected, fingerprints);
        Assert.Equal(fingerprints.Count, fingerprints.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void SessionFingerprintCoversExactlyTheFrozenMembers()
    {
        var table = adapter.Build(Input());

        var expected = CanonicalHash.Compute(
            "playtest-session",
            RulesValue.Map(
                ("seed", Seed),
                ("policy_settings", RulesValue.EmptyMap),
                ("ai_policy_version", "playtester-ai-policy-v2"),
                ("snapshot_digest", table.Bundle.Digest()),
                ("deck_fingerprints", RulesValue.List(
                    new[] { HumanDeck }.Concat(OpponentDecks)
                        .Select(deck => (RulesValue)adapter.DeckFingerprint(deck))))));

        Assert.Equal(expected, table.SessionFingerprint);
        Assert.Equal(
            new[] { HumanDeck }.Concat(OpponentDecks).ToImmutableSortedDictionary(static deck => deck.Id, adapter.DeckFingerprint),
            table.DeckFingerprints);
    }

    [Fact]
    public void SwappingTwoOpponentsChangesTheSessionFingerprintButNoDeckFingerprint()
    {
        var table = adapter.Build(Input());

        var swapped = adapter.Build(Input() with { OpponentDecks = [OpponentDecks[1], OpponentDecks[0], OpponentDecks[2]] });

        Assert.Equal(table.DeckFingerprints, swapped.DeckFingerprints);
        Assert.Equal(table.Bundle.Digest(), swapped.Bundle.Digest());
        Assert.NotEqual(table.SessionFingerprint, swapped.SessionFingerprint);
    }

    // The earlier "session fingerprint binds seed, AI policy, snapshots, and deck contents"
    // test. The AI policy version is now fixed, so only the seed, snapshots, and decks vary.
    [Fact]
    public void SessionFingerprintBindsSeedSnapshotsAndDeckContents()
    {
        var table = adapter.Build(Input());

        Assert.Equal(table.SessionFingerprint, adapter.Build(Input()).SessionFingerprint);
        Assert.NotEqual(table.SessionFingerprint, adapter.Build(Input(seed: "other-seed")).SessionFingerprint);
        Assert.NotEqual(table.SessionFingerprint, adapter.Build(Input() with { Ruleset = null }).SessionFingerprint);
    }

    [Fact]
    public void AFactsOnlyChangeChangesTheSessionFingerprintButNoDeckFingerprint()
    {
        var table = adapter.Build(Input());
        var reworded = SolRing with { OracleText = "{T}: Add {C}{C}." };

        var changed = adapter.Build(Input() with { CardFacts = FactsById(Commander, Island, reworded) });

        Assert.Equal(table.DeckFingerprints, changed.DeckFingerprints);
        Assert.NotEqual(table.Bundle.Digest(), changed.Bundle.Digest());
        Assert.NotEqual(table.SessionFingerprint, changed.SessionFingerprint);
    }

    [Fact]
    public void ADeckOnlyChangeChangesItsDeckFingerprintAndTheSessionFingerprintButNotTheBundle()
    {
        var table = adapter.Build(Input());
        var island = HumanDeck.Mainboard[0];
        var moreIslands = HumanDeck with { Mainboard = [island with { Quantity = 3 }, .. HumanDeck.Mainboard.Skip(1)] };

        var changed = adapter.Build(Input() with { HumanDeck = moreIslands });

        Assert.Equal(table.Bundle.Digest(), changed.Bundle.Digest());
        Assert.NotEqual(table.DeckFingerprints[HumanDeck.Id], changed.DeckFingerprints[HumanDeck.Id]);
        Assert.Equal(
            OpponentDecks.Select(deck => table.DeckFingerprints[deck.Id]),
            OpponentDecks.Select(deck => changed.DeckFingerprints[deck.Id]));
        Assert.NotEqual(table.SessionFingerprint, changed.SessionFingerprint);
    }

    // Covers the earlier "canonical deck expansion is independent of preload order" test.
    [Fact]
    public void ShuffledInputOrdersGiveTheSameTable()
    {
        var input = Input(banlist: Partners.Banlist) with { HumanDeck = Partners.Deck, CardFacts = Partners.CardFacts };
        var expected = adapter.Build(input);

        for (var seed = 0; seed < 25; seed++)
        {
            var random = new Random(seed);
            ImmutableArray<T> Shuffled<T>(ImmutableArray<T> values) => [.. values.OrderBy(_ => random.Next())];
            PlaytestDeck ShuffledDeck(PlaytestDeck deck) =>
                deck with { Commanders = Shuffled(deck.Commanders), Mainboard = Shuffled(deck.Mainboard) };
            var shuffledInput = input with
            {
                HumanDeck = ShuffledDeck(input.HumanDeck),
                OpponentDecks = [.. input.OpponentDecks.Select(ShuffledDeck)],
                CardFacts = input.CardFacts.OrderBy(_ => random.Next()).ToDictionary(),
                Banlist = input.Banlist! with { Entries = Shuffled(input.Banlist.Entries) },
            };

            var actual = adapter.Build(shuffledInput);

            Assert.Equal(Render(expected.Seats), Render(actual.Seats));
            Assert.Equal(expected.Assignments, actual.Assignments);
            Assert.Equal(expected.DeckFingerprints, actual.DeckFingerprints);
            Assert.Equal(expected.Bundle.Digest(), actual.Bundle.Digest());
            Assert.Equal(expected.SessionFingerprint, actual.SessionFingerprint);
        }
    }

    /// <summary>
    /// A partner deck whose mainboard repeats names and prints, so only the full sort key
    /// orders it, with a banlist of several entries.
    /// </summary>
    private sealed class PartnerTable
    {
        public PartnerTable()
        {
            var thrasios = Facts("Thrasios, Triton Hero", "Legendary Creature — Merfolk Wizard", "{G}{U}", 2m, ImmutableArray.Create("G", "U"));
            var tymna = Facts("Tymna the Weaver", "Legendary Creature — Human Cleric", "{1}{W}{B}", 3m, ImmutableArray.Create("W", "B"));
            var forest = Facts("Forest", "Basic Land — Forest", null, 0m);
            var lowerName = Facts("aether Vial", "Artifact", "{1}", 1m);
            var low = Guid.Parse("00000000-0000-0000-0000-000000000001");
            var high = Guid.Parse("ffffffff-0000-0000-0000-000000000000");
            MainboardInSortOrder =
            [
                Entry("Partners", lowerName, 1),
                Entry("Partners", forest, 4),
                Entry("Partners", Island, 5),
                Entry("Partners", Island, 2, low),
                Entry("Partners", Island, 3, high),
                Entry("Partners", SolRing, 1),
            ];
            Deck = PlaytestTableFixture.Deck(
                "Partners",
                [CommanderRow("Partners", thrasios, 1, role: "partner"), CommanderRow("Partners", tymna, 0, IdOf("print:Tymna"))],
                [.. MainboardInSortOrder.Reverse()]);
            CardFacts = FactsById(thrasios, tymna, forest, lowerName, Island, SolRing, Commander);
        }

        public PlaytestDeck Deck { get; }

        public BanlistManifest Banlist { get; } = PlaytestTableFixture.Banlist with
        {
            Entries =
            [
                new BanlistEntryManifest { NormalizedName = "b", SourceName = "B", OracleCardId = "2" },
                new BanlistEntryManifest { NormalizedName = "a", SourceName = "B" },
                new BanlistEntryManifest { NormalizedName = "b", SourceName = "B", OracleCardId = "1" },
                new BanlistEntryManifest { NormalizedName = "a", SourceName = "A", OracleCardId = "9" },

                // These two tie on normalized name, source name, and Oracle card.
                new BanlistEntryManifest { NormalizedName = "c", SourceName = "C", OracleCardId = "3", RestrictionKind = "banned" },
                new BanlistEntryManifest
                {
                    NormalizedName = "c",
                    SourceName = "C",
                    OracleCardId = "3",
                    RestrictionKind = "banned_as_companion",
                    ConditionText = "as a companion",
                },
            ],
        };

        public ImmutableArray<PlaytestDeckEntry> MainboardInSortOrder { get; }

        public IReadOnlyDictionary<Guid, DeckCatalogCardFacts> CardFacts { get; }
    }
}
