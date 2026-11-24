using System.Text;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckCards;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckServicesTestHost;

namespace Grimoire.Server.IntegrationTests.Decks.Construction;

/// <summary>
/// The deck content fingerprint: its canonical text and hash, which tuple fields feed it,
/// which row fields do not, and that it ignores input order and the owning deck.
/// </summary>
[Collection(DeckConstructionPostgreSqlTestGroup.Name)]
public sealed class DeckContentFingerprintTests(PostgreSqlFixture fixture)
{
    private static readonly Guid PrintIslandLea = Guid.Parse("90a57c0e-fa61-45ef-955d-d296403967d5");
    private static readonly Guid FirstDesignation = Guid.Parse("00000000-0000-4000-8000-0000000000d1");
    private static readonly Guid SecondDesignation = Guid.Parse("00000000-0000-4000-8000-0000000000d2");

    [Fact]
    public void TheCanonicalTextAndHashArePinned()
    {
        var (entries, commanders) = Content(Guid.NewGuid());

        Assert.Equal(
            "[\"grimoire-deck-content-v1\"," +
            "[[\"mainboard\",\"4457ed35-7c10-48c8-9776-456485fdf070\",null,4]," +
            "[\"sideboard\",\"b2c6aa39-2d2a-459c-a555-fb48ba993373\",\"90a57c0e-fa61-45ef-955d-d296403967d5\",1]]," +
            "[[0,\"commander\",\"7e6b9b59-cd68-4e3c-827b-38833c92d6eb\",\"c34ae834-775e-447a-a330-0270c227c667\",\"00000000-0000-4000-8000-0000000000d1\"]," +
            "[1,\"partner\",\"3d867016-2601-4a37-a73d-308898d3bd37\",null,\"00000000-0000-4000-8000-0000000000d2\"]]]",
            Encoding.UTF8.GetString(DeckContentFingerprint.CanonicalBytes(entries, commanders)));
        Assert.Equal(
            "2a6231e7890c9e2d1d685cbab131fa9bb25bbbf982407b470869bb33bd0acbd1",
            DeckContentFingerprint.Compute(entries, commanders));
    }

    [Fact]
    public void ARoleChangeAltersTheFingerprint()
    {
        var (entries, commanders) = Content(Guid.NewGuid());
        var before = DeckContentFingerprint.Compute(entries, commanders);

        commanders[0].Role = "commander";

        Assert.NotEqual(before, DeckContentFingerprint.Compute(entries, commanders));
    }

    [Fact]
    public void EveryOtherTupleFieldFeedsTheFingerprint()
    {
        var baseline = Fingerprint(static (_, _) => { });
        var changes = new Action<List<DeckEntryRow>, List<DeckCommanderRow>>[]
        {
            static (entries, _) => entries[0].Section = "maybeboard",
            static (entries, _) => entries[0].OracleCardId = SolRing,
            static (entries, _) => entries[0].CatalogPrintId = null,
            static (entries, _) => entries[0].Quantity = 5,
            static (_, commanders) => commanders[0].Position = 2,
            static (_, commanders) => commanders[0].OracleCardId = Krenko,
            static (_, commanders) => commanders[1].CatalogPrintId = null,
            static (_, commanders) => commanders[0].CommanderDesignationId = Guid.Parse("00000000-0000-4000-8000-0000000000d3")
        };

        var fingerprints = changes.Select(Fingerprint).ToList();
        Assert.DoesNotContain(baseline, fingerprints);
        Assert.Equal(changes.Length, fingerprints.Distinct().Count());
    }

    [Fact]
    public void RowIdentifiersTimestampsAndTheDeckDoNotFeedTheFingerprint()
    {
        var (entries, commanders) = Content(Guid.NewGuid());
        var (otherEntries, otherCommanders) = Content(Guid.NewGuid());
        foreach (var entry in otherEntries)
        {
            entry.Id = Guid.NewGuid();
            entry.InsertedAt = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
            entry.UpdatedAt = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        }

        foreach (var commander in otherCommanders)
        {
            commander.Id = Guid.NewGuid();
            commander.InsertedAt = new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
            commander.UpdatedAt = new DateTime(2031, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        }

        Assert.Equal(DeckContentFingerprint.Compute(entries, commanders), DeckContentFingerprint.Compute(otherEntries, otherCommanders));
    }

    [Fact]
    public void ShuffledInputGivesTheSameFingerprint()
    {
        var (entries, commanders) = Content(Guid.NewGuid());
        var expected = DeckContentFingerprint.Compute(entries, commanders);

        for (var seed = 0; seed < 10; seed++)
        {
            var random = new Random(seed);
            Assert.Equal(
                expected,
                DeckContentFingerprint.Compute(
                    [.. entries.OrderBy(_ => random.Next())],
                    [.. commanders.OrderBy(_ => random.Next())]));
        }

        Assert.Equal(expected, DeckContentFingerprint.Compute(Enumerable.Reverse(entries), Enumerable.Reverse(commanders)));
    }

    [Fact]
    public async Task TwoDecksWithTheSameContentShareAFingerprint()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var other = await host.NewUserAsync();
        var first = await host.CreateDeckAsync(owner, "First");
        var second = await host.CreateDeckAsync(other, "Second", "modern");

        await host.PutEntryAsync(owner, first, "mainboard", LightningBolt, 4);
        await host.PutEntryAsync(owner, first, "sideboard", Island, 1, PrintIslandLea);
        host.Clock.Advance(TimeSpan.FromHours(1));
        await host.PutEntryAsync(other, second, "sideboard", Island, 1, PrintIslandLea);
        await host.PutEntryAsync(other, second, "mainboard", LightningBolt, 4);

        var one = await host.ConstructionAsync(owner, first);
        var two = await host.ConstructionAsync(other, second);
        var empty = await host.ConstructionAsync(owner, await host.CreateDeckAsync(owner, "Empty"));
        Assert.Equal(one.ContentFingerprint, two.ContentFingerprint);
        Assert.Equal(DeckContentFingerprint.Compute([], []), empty.ContentFingerprint);
        Assert.NotEqual(empty.ContentFingerprint, one.ContentFingerprint);
    }

    private static string Fingerprint(Action<List<DeckEntryRow>, List<DeckCommanderRow>> change)
    {
        var (entries, commanders) = Content(Guid.NewGuid());
        change(entries, commanders);
        return DeckContentFingerprint.Compute(entries, commanders);
    }

    /// <summary>
    /// Two entries and two commanders, deliberately out of canonical order: index 0 is the
    /// sideboard Island print and the partner Thrasios; index 1 is the mainboard Bolt and Atraxa.
    /// </summary>
    private static (List<DeckEntryRow> Entries, List<DeckCommanderRow> Commanders) Content(Guid deckId)
    {
        var now = new DateTime(2026, 11, 24, 12, 0, 0, DateTimeKind.Unspecified);
        return (
            [
                new DeckEntryRow { Id = Guid.NewGuid(), DeckId = deckId, Section = "sideboard", OracleCardId = Island, CatalogPrintId = PrintIslandLea, Quantity = 1, InsertedAt = now, UpdatedAt = now },
                new DeckEntryRow { Id = Guid.NewGuid(), DeckId = deckId, Section = "mainboard", OracleCardId = LightningBolt, CatalogPrintId = null, Quantity = 4, InsertedAt = now, UpdatedAt = now }
            ],
            [
                new DeckCommanderRow { Id = Guid.NewGuid(), DeckId = deckId, Position = 1, Role = "partner", OracleCardId = Thrasios, CatalogPrintId = null, CommanderDesignationId = SecondDesignation, InsertedAt = now, UpdatedAt = now },
                new DeckCommanderRow { Id = Guid.NewGuid(), DeckId = deckId, Position = 0, Role = "commander", OracleCardId = Atraxa, CatalogPrintId = AtraxaC16, CommanderDesignationId = FirstDesignation, InsertedAt = now, UpdatedAt = now }
            ]);
    }
}
