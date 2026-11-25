using Grimoire.Server.Features.Playtesting.Internal.Coverage;

namespace Grimoire.Server.IntegrationTests.Playtesting;

/// <summary>
/// The <c>playtest-coverage</c> argument contract: one selected table with exactly three
/// opponents, or the Commander-legal catalog, each with an optional bare <c>--json</c>; usage
/// errors never echo a value.
/// </summary>
public sealed class PlaytestCoverageArgumentsTests
{
    private const string Human = "a1000000-0000-4000-8000-000000000001";

    [Fact]
    public void ASelectedTableKeepsTheOpponentsAsGivenInOrder()
    {
        Assert.True(PlaytestCoverageArguments.TryParse(
            [
                "--user-email", " owner@example.test ", "--human-deck-id", Human,
                "--opponent-deck-id", "b", "--Opponent-Deck-Id=a", "--opponent-deck-id", "not-a-guid", "--json"
            ],
            out var parsed,
            out var error));

        Assert.Null(error);
        var table = Assert.IsType<PlaytestCoverageArguments.SelectedTable>(parsed);
        Assert.Equal("owner@example.test", table.UserEmail);
        Assert.Equal(Guid.Parse(Human), table.HumanDeckId);
        Assert.Equal(["b", "a", "not-a-guid"], table.OpponentDeckIds);
        Assert.True(table.Json);
    }

    [Fact]
    public void TheCatalogModeTakesOnlyItsFlagAndJson()
    {
        Assert.True(PlaytestCoverageArguments.TryParse(["--commander-catalog"], out var plain, out _));
        Assert.False(Assert.IsType<PlaytestCoverageArguments.CommanderCatalog>(plain).Json);

        Assert.True(PlaytestCoverageArguments.TryParse(["--JSON", "--commander-catalog"], out var json, out _));
        Assert.True(Assert.IsType<PlaytestCoverageArguments.CommanderCatalog>(json).Json);
    }

    public static TheoryData<string[], string> Refusals() => new()
    {
        { [], "needs --user-email and --human-deck-id, or --commander-catalog" },
        { ["--commander-catalog", "--user-email", "secret@example.test"], "--commander-catalog takes no table flags" },
        { ["--commander-catalog", "--commander-catalog"], "--commander-catalog may appear once" },
        { ["--commander-catalog", "--json=out.json"], "--json takes no value" },
        { ["--commander-catalog", "--json", "--json"], "--json may appear once" },
        { ["--commander-catalog", "--secret-flag"], "takes --user-email" },
        { ["--user-email", "--human-deck-id", Human], "--user-email needs a value" },
        { ["--user-email", "a@example.test", "--user-email", "secret@example.test"], "--user-email may appear once" },
        { ["--user-email", "a@example.test", "--human-deck-id", "secret-deck", "--opponent-deck-id", "1", "--opponent-deck-id", "2", "--opponent-deck-id", "3"], "--human-deck-id must be a deck identifier" },
        { ["--user-email", "a@example.test", "--human-deck-id", Human, "--opponent-deck-id", "1", "--opponent-deck-id", "2"], "--opponent-deck-id must appear exactly 3 times" },
        { ["--user-email", "a@example.test", "--human-deck-id", Human, "--opponent-deck-id", "1", "--opponent-deck-id", "2", "--opponent-deck-id", "3", "--opponent-deck-id", "4"], "--opponent-deck-id must appear exactly 3 times" }
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void UsageErrorsNameTheFlagAndNeverTheValue(string[] arguments, string expected)
    {
        Assert.False(PlaytestCoverageArguments.TryParse(arguments, out var parsed, out var error));

        Assert.Null(parsed);
        Assert.Contains(expected, error, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("example.test", error, StringComparison.Ordinal);
    }
}
