using System.Collections.Immutable;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Playtesting.Adapter.PlaytestTableFixture;

namespace Grimoire.Server.IntegrationTests.Playtesting.Adapter;

/// <summary>
/// The table the adapter builds from fake facts: seats, ordering, libraries, the catalog, the
/// manifests, and the capability bundle.
/// </summary>
public sealed class PlaytestAdapterTableTests
{
    private readonly PlaytestAdapter adapter = NewAdapter();

    [Fact]
    public void BuildsFourSeatsWithTheHumanDeckFirst()
    {
        var table = adapter.Build(Input());

        Assert.Equal(["p1", "p2", "p3", "p4"], table.Seats.Select(static seat => seat.PlayerId));
        Assert.All(table.Seats, static seat => Assert.Equal(40, seat.Life));
        Assert.All(table.Seats, static seat => Assert.Empty(seat.Battlefield));
        Assert.Equal(
            [
                new PlaytestSeatAssignment("p1", HumanDeck.Id, "Human Deck", PlaytestSeatController.Human, null),
                new PlaytestSeatAssignment("p2", OpponentDecks[0].Id, "Opponent A", PlaytestSeatController.Ai, "playtester-ai-policy-v2"),
                new PlaytestSeatAssignment("p3", OpponentDecks[1].Id, "Opponent B", PlaytestSeatController.Ai, "playtester-ai-policy-v2"),
                new PlaytestSeatAssignment("p4", OpponentDecks[2].Id, "Opponent C", PlaytestSeatController.Ai, "playtester-ai-policy-v2"),
            ],
            table.Assignments);
        Assert.Equal("playtester-ai-policy-v2", table.AiPolicyVersion);
        Assert.Equal(Seed, table.Seed);
    }

    [Fact]
    public void OpponentsTakeSeatsInRequestOrder()
    {
        ImmutableArray<PlaytestDeck> reversed = [.. OpponentDecks.Reverse()];

        var table = adapter.Build(Input() with { OpponentDecks = reversed });

        Assert.Equal(
            [HumanDeck.Id, .. reversed.Select(static deck => deck.Id)],
            table.Assignments.Select(static assignment => assignment.DeckId));
    }

    [Fact]
    public void RefusesATableWithoutExactlyThreeOpponents()
    {
        Assert.Throws<ArgumentException>(() => adapter.Build(Input() with { OpponentDecks = [.. OpponentDecks.Take(2)] }));
        Assert.Throws<ArgumentException>(() => adapter.Build(Input() with { OpponentDecks = default }));
    }

    [Fact]
    public void CommandersOrderByPositionThenTimeThenNameThenIdentifiers()
    {
        var thrasios = Facts("Thrasios, Triton Hero", "Legendary Creature — Merfolk Wizard", "{G}{U}", 2m);
        var tymna = Facts("Tymna the Weaver", "Legendary Creature — Human Cleric", "{1}{W}{B}", 3m);
        var deck = Deck(
            "Partners",
            [CommanderRow("Partners", thrasios, 1), CommanderRow("Partners", tymna, 0)],
            []);

        Assert.Equal(["Tymna the Weaver", "Thrasios, Triton Hero"], PlaytestAdapter.OrderedCommanders(deck).Select(static row => row.Name));

        var samePosition = deck with
        {
            Commanders =
            [
                CommanderRow("Partners", tymna, 0) with { InsertedAt = UpdatedAt.AddSeconds(1) },
                CommanderRow("Partners", thrasios, 0),
            ],
        };
        Assert.Equal(["Thrasios, Triton Hero", "Tymna the Weaver"], PlaytestAdapter.OrderedCommanders(samePosition).Select(static row => row.Name));

        var sameTime = deck with
        {
            Commanders = [CommanderRow("Partners", tymna, 0), CommanderRow("Partners", thrasios, 0)],
        };
        Assert.Equal(["Thrasios, Triton Hero", "Tymna the Weaver"], PlaytestAdapter.OrderedCommanders(sameTime).Select(static row => row.Name));
    }

    [Fact]
    public void MainboardOrdersByCaseFoldedNameThenIdentifiersAndDropsNonPositiveQuantities()
    {
        var lower = Facts("aether Vial", "Artifact", "{1}", 1m);
        var upper = Facts("Brainstorm", "Instant", "{U}", 1m);
        var unnamed = new PlaytestDeckEntry(IdOf("entry:unnamed"), IdOf("Unnamed"), null, 1, null);
        var low = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var high = Guid.Parse("ffffffff-0000-0000-0000-000000000000");
        var deck = Deck(
            "Order",
            [],
            [
                Entry("Order", upper, 1),
                Entry("Order", SolRing, 1, high),
                Entry("Order", SolRing, 1, low),
                Entry("Order", SolRing, 1),
                Entry("Order", lower, 1),
                unnamed,
                Entry("Order", Island, 0),
            ]);

        var ordered = PlaytestAdapter.OrderedMainboard(deck);

        Assert.Equal(
            [null, "aether Vial", "Brainstorm", "Sol Ring", "Sol Ring", "Sol Ring"],
            ordered.Select(static entry => entry.Name));
        Assert.Equal([null, low, high], ordered.Skip(3).Select(static entry => entry.CatalogPrintId));
        Assert.DoesNotContain(ordered, static entry => entry.Quantity <= 0);
    }

    [Fact]
    public void LibrariesHoldOneCardPerPositiveCopyInSortOrder()
    {
        var withZero = HumanDeck with { Mainboard = [.. HumanDeck.Mainboard, Entry("Human Deck", SideboardOnly, 0)] };

        var table = adapter.Build(Input() with { HumanDeck = withZero });
        var human = table.Seats[0];

        Assert.Equal(["Island", "Island", "Sol Ring"], human.Library.Select(static card => card.Name));
        Assert.Equal(
            [Island.OracleCardId, Island.OracleCardId, SolRing.OracleCardId],
            human.Library.Select(static card => card.CardId));
        Assert.All(human.Library, static card => Assert.Null(card.CommanderDesignationId));
        Assert.Equal([3, 1, 1], table.Seats.Skip(1).Select(static seat => seat.Library.Length));
    }

    [Fact]
    public void CommanderCardsCarryTheirDesignation()
    {
        var table = adapter.Build(Input());

        var commander = Assert.Single(table.Seats[0].Commanders);
        Assert.Equal(Commander.OracleCardId, commander.CardId);
        Assert.Equal("Test Commander", commander.Name);
        Assert.Equal(HumanDeck.Commanders[0].DesignationId.ToString("D"), commander.CommanderDesignationId);
    }

    [Fact]
    public void CatalogHoldsOneNormalizedSnapshotPerDeckCardByFoldedNameThenIdentifier()
    {
        var table = adapter.Build(Input());
        var catalog = table.Bundle.Catalog!;

        Assert.Equal("deck-playtest-catalog-v1", catalog.Version);
        Assert.Equal(
            new[] { Commander, Island, SolRing }.Select(static facts => facts.OracleCardId).Order(StringComparer.Ordinal),
            catalog.CardsByOracleId.Keys);
        foreach (var facts in new[] { Commander, Island, SolRing })
        {
            Assert.Equal(
                Render(CardSnapshotNormalizer.Normalize(adapter.MapFacts(facts))),
                Render(catalog.CardsByOracleId[facts.OracleCardId]));
        }

        var snapshots = adapter.CatalogSnapshots([HumanDeck, .. OpponentDecks], CardFacts);
        Assert.Equal(["Island", "Sol Ring", "Test Commander"], snapshots.Select(static snapshot => snapshot.Name));

        var twin = Facts("island", "Basic Land — Island", null, 0m);
        var withTwin = HumanDeck with { Mainboard = [.. HumanDeck.Mainboard, Entry("Human Deck", twin, 1)] };
        var twinSnapshots = adapter.CatalogSnapshots([withTwin], FactsById(Commander, Island, SolRing, twin));
        Assert.Equal(
            new[] { Island.OracleCardId, twin.OracleCardId }.Order(StringComparer.Ordinal),
            twinSnapshots.Take(2).Select(static snapshot => snapshot.OracleCardId));
    }

    [Fact]
    public void ACardWithoutFactsHasNoSnapshotOrCapabilityButKeepsItsSeatCards()
    {
        var facts = FactsById(Commander, Island);

        var table = adapter.Build(Input() with { CardFacts = facts });

        Assert.DoesNotContain(SolRing.OracleCardId, table.Bundle.Catalog!.CardsByOracleId.Keys);
        Assert.DoesNotContain(SolRing.OracleCardId, table.Bundle.Capabilities!.CardsByOracleId.Keys);
        var solRing = Assert.Single(table.Seats[0].Library, static card => card.CardId == SolRing.OracleCardId);
        Assert.Equal("Sol Ring", solRing.Name);
        Assert.True(RulesEngine.NewGame(table.Bundle, Format.Commander, table.Seats, table.Seed).IsSuccess);
    }

    [Fact]
    public void ManifestsPassThroughAndAreNullWhenAbsent()
    {
        var table = adapter.Build(Input());

        Assert.Same(Ruleset, table.Bundle.Ruleset);
        Assert.Equal("commander-banlist-v1", table.Bundle.Banlist!.Version);
        Assert.Equal("Test Ban", Assert.Single(table.Bundle.Banlist.Entries).SourceName);

        var absent = adapter.Build(Input() with { Ruleset = null, Banlist = null });

        Assert.Null(absent.Bundle.Ruleset);
        Assert.Null(absent.Bundle.Banlist);
    }

    [Fact]
    public void BanlistEntriesOrderByNormalizedNameThenSourceNameThenOracleCard()
    {
        BanlistEntryManifest Ban(string normalized, string source, string? oracle) =>
            new() { NormalizedName = normalized, SourceName = source, OracleCardId = oracle, RestrictionKind = "banned" };
        var banlist = Banlist with
        {
            Entries = [Ban("b", "B", "2"), Ban("a", "B", null), Ban("b", "B", "1"), Ban("a", "A", "9")],
        };

        var entries = adapter.Build(Input(banlist: banlist)).Bundle.Banlist!.Entries;

        Assert.Equal(["a/A/9", "a/B/", "b/B/1", "b/B/2"], entries.Select(static entry => $"{entry.NormalizedName}/{entry.SourceName}/{entry.OracleCardId}"));
    }

    [Fact]
    public void CapabilityBundleIsCompiledAtTheEpochWithItsDigestVersion()
    {
        var table = adapter.Build(Input());
        var capabilities = table.Bundle.Capabilities!;

        var expected = CapabilitySupport.Build([.. new[] { Commander, Island, SolRing }.Select(adapter.MapFacts)], DateTimeOffset.UnixEpoch);

        // The version is the digest of the cards, the unsupported set, and the tiers.
        Assert.Matches("^capabilities-[0-9a-f]{64}$", capabilities.Version);
        Assert.Equal(expected.Version, capabilities.Version);
        Assert.Equal(expected.UnsupportedCardIds, capabilities.UnsupportedCardIds);
        Assert.Equal(DateTimeOffset.UnixEpoch, capabilities.BuiltAt);
        Assert.Equal(table.Bundle.Catalog!.CardsByOracleId.Keys, capabilities.CardsByOracleId.Keys);
        Assert.Equal(SupportStatus.Supported, capabilities.CardsByOracleId[Island.OracleCardId].SupportStatus);
        Assert.Equal(table.Bundle.Digest(), adapter.Build(Input()).Bundle.Digest());
    }

    [Fact]
    public void RegistersOneAdapterInstance()
    {
        using var provider = new ServiceCollection().AddSingleton(CapabilitySupport).AddPlaytestAdapter().BuildServiceProvider();

        var first = provider.GetRequiredService<IPlaytestAdapter>();

        Assert.IsType<PlaytestAdapter>(first);
        Assert.Same(first, provider.GetRequiredService<IPlaytestAdapter>());
    }

    // The adapter assertions of the earlier "builds pure deterministic inputs for all four
    // selected seats" test.
    [Fact]
    public void BuildsDeterministicInputsTheEngineAccepts()
    {
        var table = adapter.Build(Input());

        Assert.Equal(["p1", "p2", "p3", "p4"], table.Seats.Select(static seat => seat.PlayerId));
        Assert.Equal(
            [PlaytestSeatController.Human, PlaytestSeatController.Ai, PlaytestSeatController.Ai, PlaytestSeatController.Ai],
            table.Assignments.Select(static assignment => assignment.Controller));
        Assert.Equal([40L, 40L, 40L, 40L], table.Seats.Select(static seat => seat.Life));
        Assert.Equal(HumanDeck.Id, table.Assignments[0].DeckId);
        Assert.Equal("synthetic-rules-v1", table.Bundle.Ruleset!.RulesVersion);
        Assert.Equal("commander-banlist-v1", table.Bundle.Banlist!.Version);
        Assert.Matches("^capabilities-[0-9a-f]{64}$", table.Bundle.Capabilities!.Version);
        Assert.Equal(DateTimeOffset.UnixEpoch, table.Bundle.Capabilities.BuiltAt);
        Assert.Equal("Test Commander", Assert.Single(table.Seats[0].Commanders).Name);
        Assert.All(table.Assignments.Skip(1), assignment => Assert.Equal(table.AiPolicyVersion, assignment.AiPolicyVersion));

        var libraryNames = table.Seats[0].Library.Select(static card => card.Name).ToList();
        Assert.Equal(2, libraryNames.Count(static name => name == "Island"));
        Assert.DoesNotContain("Sideboard Only", libraryNames);
        Assert.DoesNotContain("Maybe Only", libraryNames);
        Assert.DoesNotContain(SideboardOnly.OracleCardId, table.Bundle.Catalog!.CardsByOracleId.Keys);
        Assert.DoesNotContain(MaybeOnly.OracleCardId, table.Bundle.Catalog.CardsByOracleId.Keys);

        Assert.Equal(
            new[] { HumanDeck.Id }.Concat(OpponentDecks.Select(static deck => deck.Id)).Order(),
            table.DeckFingerprints.Keys);
        Assert.Matches("^[0-9a-f]{64}$", table.SessionFingerprint);

        var game = RulesEngine.NewGame(table.Bundle, Format.Commander, table.Seats, table.Seed);

        Assert.True(game.IsSuccess);
        Assert.Equal(["p1", "p2", "p3", "p4"], game.Value!.TurnOrder);
        Assert.Equal(table.Bundle.Digest(), game.Value.SnapshotDigest);
        Assert.Equal("Test Commander", Assert.Single(game.Value.Players["p1"].Zones.Command).Name);
    }
}
