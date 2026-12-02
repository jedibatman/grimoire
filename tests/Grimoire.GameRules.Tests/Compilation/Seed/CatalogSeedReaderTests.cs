using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Architecture;

namespace Grimoire.GameRules.Tests.Compilation.Seed;

public sealed class CatalogSeedReaderTests
{
    private static string FixtureDirectory => Path.Combine(RepositoryPaths.Root, "tests", "Fixtures", "catalog", "card-facts-agreement");

    [Fact]
    public void TheSeedReaderMapsEachFixturePrintToItsExpectedFacts()
    {
        using var payloads = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(FixtureDirectory, "payloads.json")));
        var expected = JsonSerializer.Deserialize<CatalogCardFacts[]>(File.ReadAllBytes(Path.Combine(FixtureDirectory, "expected-facts.json")))!;
        var prints = payloads.RootElement.EnumerateArray().ToArray();

        Assert.Equal(12, prints.Length);
        Assert.Equal(prints.Length, expected.Length);
        for (var index = 0; index < prints.Length; index++)
        {
            Assert.Equal(Comparable(expected[index]), Comparable(CatalogSeedReader.Facts(prints[index])));
        }
    }

    [Fact]
    public void PrintsWithoutAnOracleIdAreSkippedAndOnlyCommanderLegalCardsAreKept()
    {
        var cards = CatalogSeedReader.CommanderLegalCards(Stream(
            Print("b0000000-0000-0000-0000-000000000002", "Legal Two", "legal", oldschool: "legal"),
            Print(null, "No Oracle", "legal"),
            Print("", "Empty Oracle", "legal"),
            Print("a0000000-0000-0000-0000-000000000001", "Banned One", "banned"),
            Print("c0000000-0000-0000-0000-000000000003", "Legal Three", "legal"),
            Print("b0000000-0000-0000-0000-000000000002", "Legal Two", "legal", oldschool: "not_legal")));

        Assert.Equal(["Legal Three", "Legal Two"], cards.Select(static card => card.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["b0000000-0000-0000-0000-000000000002", "c0000000-0000-0000-0000-000000000003"],
            cards.Select(static card => card.OracleCardId));
        Assert.Equal("legal", cards[0].Legalities!["oldschool"]);
    }

    [Fact]
    public void PrintsThatDisagreeOnAFactOrOnCommanderLegalityFail()
    {
        var text = Assert.Throws<InvalidOperationException>(() => CatalogSeedReader.CommanderLegalCards(Stream(
            Print("b0000000-0000-0000-0000-000000000002", "Legal Two", "legal"),
            Print("b0000000-0000-0000-0000-000000000002", "Legal Two", "legal", text: "Flying"))));
        var legality = Assert.Throws<InvalidOperationException>(() => CatalogSeedReader.CommanderLegalCards(Stream(
            Print("b0000000-0000-0000-0000-000000000002", "Legal Two", "legal"),
            Print("b0000000-0000-0000-0000-000000000002", "Legal Two", "banned"))));

        Assert.Contains("Legal Two", text.Message, StringComparison.Ordinal);
        Assert.Contains("b0000000-0000-0000-0000-000000000002", legality.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCommittedSeedHasNoDisagreeingPrintsAndItsCommanderLegalCount()
    {
        var cards = CatalogSeedReader.CommittedCommanderLegalCards;

        // The committed support manifest pins the count its regeneration saw.
        Assert.Equal(SupportManifestBuilder.Parse(File.ReadAllText(SupportManifestBuilder.SeedManifestPath)).Header.Cards, cards.Length);
    }

    /// <summary>The facts as JSON, with legalities in ordinal key order.</summary>
    private static string Comparable(CatalogCardFacts facts) =>
        JsonSerializer.Serialize(facts with { Legalities = facts.Legalities is { } legalities ? SortedKeyed.From(legalities) : null });

    private static string Print(string? oracleId, string name, string commander, string text = "", string oldschool = "not_legal") =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["oracle_id"] = oracleId,
            ["name"] = name,
            ["layout"] = "normal",
            ["oracle_text"] = text,
            ["type_line"] = "Creature",
            ["legalities"] = new Dictionary<string, string> { ["commander"] = commander, ["oldschool"] = oldschool },
        }.Where(static pair => pair.Value is not null).ToDictionary());

    private static MemoryStream Stream(params ImmutableArray<string> prints) => new(Encoding.UTF8.GetBytes("[" + string.Join(",", prints) + "]"));
}
