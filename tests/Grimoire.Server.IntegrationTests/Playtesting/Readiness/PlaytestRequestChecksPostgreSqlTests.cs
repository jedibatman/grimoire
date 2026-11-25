using System.Collections.Immutable;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Playtesting.Readiness.PlaytestReadinessTestHost;
using Rejections = Grimoire.Server.Features.Playtesting.Internal.Readiness.PlaytestRequestRejections;

namespace Grimoire.Server.IntegrationTests.Playtesting.Readiness;

/// <summary>
/// The opponent checks of a table request through the real Decks reader: the route's deck
/// first, then the six refusals in order with their sentences, the first four before any
/// opponent is read.
/// </summary>
[Collection(PlaytestReadinessPostgreSqlTestGroup.Name)]
public sealed class PlaytestRequestChecksPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static void AssertRefused(PlaytestPreparation preparation, string reason, string message)
    {
        var invalid = Assert.IsType<PlaytestPreparation.RequestInvalid>(preparation);
        Assert.Equal((reason, message), (invalid.Reason, invalid.Message));
    }

    private static Task<PlaytestPreparation> PrepareTextAsync(PlaytestReadinessTestHost host, Guid owner, Guid human, params string?[] opponents) =>
        host.Readiness.PrepareAsync(owner, new PlaytestTableRequest(human, [.. opponents.Select(static id => id!)]), Seed, Cancellation);

    [Fact]
    public async Task TheRoutesDeckIsCheckedFirst()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var other = await host.NewUserAsync();
        var foreign = await host.ReadyDeckAsync(other, "Foreign Route");

        Assert.IsType<PlaytestPreparation.DeckNotFound>(await PrepareTextAsync(host, owner, Guid.NewGuid(), "not-a-deck"));
        Assert.IsType<PlaytestPreparation.DeckNotFound>(await PrepareTextAsync(host, owner, foreign));
        Assert.Equal([foreign], host.Reader.Reads.Skip(1));
    }

    [Fact]
    public async Task EachRefusalCarriesItsSentence()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var other = await host.NewUserAsync();
        var (human, opponents) = await host.ReadyTableAsync(owner);
        var a = opponents[0].ToString("D");
        var b = opponents[1].ToString("D");
        var c = opponents[2].ToString("D");
        var foreign = await host.ReadyDeckAsync(other, "Foreign Opponent");
        var modern = await host.Decks.CreateDeckAsync(owner, "Modern Opponent", "modern");

        // Row 1: an identifier that does not parse is treated as a deck that is not there.
        AssertRefused(await PrepareTextAsync(host, owner, human, a, b, "not-a-deck"), Rejections.MalformedOpponent, "One selected deck is no longer available.");
        AssertRefused(await PrepareTextAsync(host, owner, human, a, b, null), Rejections.MalformedOpponent, "One selected deck is no longer available.");
        AssertRefused(await PrepareTextAsync(host, owner, human, a, b, c.Replace("-", string.Empty, StringComparison.Ordinal)), Rejections.MalformedOpponent, "One selected deck is no longer available.");
        AssertRefused(await PrepareTextAsync(host, owner, human, a, b, " " + c), Rejections.MalformedOpponent, "One selected deck is no longer available.");
        AssertRefused(await PrepareTextAsync(host, owner, human, a, b, c + "\n"), Rejections.MalformedOpponent, "One selected deck is no longer available.");

        // Row 2.
        AssertRefused(await PrepareTextAsync(host, owner, human, a, b), Rejections.OpponentCount, "Choose exactly three opponent decks.");
        AssertRefused(await PrepareTextAsync(host, owner, human, a, b, c, foreign.ToString("D")), Rejections.OpponentCount, "Choose exactly three opponent decks.");
        AssertRefused(await PrepareTextAsync(host, owner, human), Rejections.OpponentCount, "Choose exactly three opponent decks.");

        // Row 3, with differently cased spellings of the same deck.
        AssertRefused(await PrepareTextAsync(host, owner, human, a, b, a.ToUpperInvariant()), Rejections.DuplicateOpponent, "Choose three different opponent decks.");

        // Row 4.
        AssertRefused(await PrepareTextAsync(host, owner, human, a, b, human.ToString("D")), Rejections.HumanAsOpponent, "The active deck cannot also be an opponent.");

        // Row 5: a foreign deck and a missing one answer alike.
        AssertRefused(await host.PrepareAsync(owner, human, opponents[0], opponents[1], foreign), Rejections.OpponentUnavailable, "One selected opponent deck is no longer available.");
        AssertRefused(await host.PrepareAsync(owner, human, opponents[0], opponents[1], Guid.NewGuid()), Rejections.OpponentUnavailable, "One selected opponent deck is no longer available.");

        // Row 6: an opponent, or the route's own deck, outside the Commander format.
        AssertRefused(await host.PrepareAsync(owner, human, opponents[0], opponents[1], modern), Rejections.OpponentNotCommander, "Every selected deck must use the Commander format.");
        AssertRefused(await host.PrepareAsync(owner, modern, opponents), Rejections.OpponentNotCommander, "Every selected deck must use the Commander format.");
    }

    [Fact]
    public async Task TheRefusalsApplyInOrder()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var other = await host.NewUserAsync();
        var (human, opponents) = await host.ReadyTableAsync(owner);
        var foreign = await host.ReadyDeckAsync(other, "Foreign Order");
        var modern = await host.Decks.CreateDeckAsync(owner, "Modern Order", "modern");
        var modernB = await host.Decks.CreateDeckAsync(owner, "Modern Order B", "modern");

        // Row 1 before row 2.
        AssertRefused(await PrepareTextAsync(host, owner, human, "not-a-deck", opponents[0].ToString("D")), Rejections.MalformedOpponent, "One selected deck is no longer available.");

        // Row 2 before row 5.
        AssertRefused(await host.PrepareAsync(owner, human, Guid.NewGuid(), foreign), Rejections.OpponentCount, "Choose exactly three opponent decks.");

        // Row 3 before row 6.
        AssertRefused(await host.PrepareAsync(owner, human, opponents[0], modern, modern), Rejections.DuplicateOpponent, "Choose three different opponent decks.");

        // Row 4 before rows 5 and 6.
        AssertRefused(await host.PrepareAsync(owner, human, human, modern, foreign), Rejections.HumanAsOpponent, "The active deck cannot also be an opponent.");

        // Row 5 before row 6, whichever comes first in the request.
        AssertRefused(await host.PrepareAsync(owner, human, modern, foreign, opponents[0]), Rejections.OpponentUnavailable, "One selected opponent deck is no longer available.");
        AssertRefused(await host.PrepareAsync(owner, modern, modernB, opponents[0], Guid.NewGuid()), Rejections.OpponentUnavailable, "One selected opponent deck is no longer available.");
    }

    [Fact]
    public async Task TheFirstFourRefusalsReadOnlyTheRoutesDeck()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var (human, opponents) = await host.ReadyTableAsync(owner);
        ImmutableArray<string?[]> requests =
        [
            ["not-a-deck", opponents[0].ToString("D"), opponents[1].ToString("D")],
            [opponents[0].ToString("D"), opponents[1].ToString("D")],
            [opponents[0].ToString("D"), opponents[0].ToString("D"), opponents[1].ToString("D")],
            [opponents[0].ToString("D"), opponents[1].ToString("D"), human.ToString("D")],
        ];

        foreach (var request in requests)
        {
            host.ResetCounts();

            Assert.IsType<PlaytestPreparation.RequestInvalid>(await PrepareTextAsync(host, owner, human, request));

            Assert.Equal([human], host.Reader.Reads);
            Assert.Equal((1, 0, 0, 0), (host.Rulesets.Reads, host.Banlists.Reads, host.CatalogReadiness.Reads, host.Cards.Reads));
        }

        // Rows 5 and 6 read the opponents, and nothing past them.
        host.ResetCounts();
        Assert.IsType<PlaytestPreparation.RequestInvalid>(await host.PrepareAsync(owner, human, opponents[0], Guid.NewGuid(), opponents[1]));
        Assert.Equal([human, opponents[0]], host.Reader.Reads.Take(2));
        Assert.Equal((0, 0, 0), (host.Banlists.Reads, host.CatalogReadiness.Reads, host.Cards.Reads));
    }

    [Fact]
    public void TheRequestChecksNeedNoDeck()
    {
        var human = Guid.NewGuid();
        var opponents = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };

        Assert.Null(PlaytestRequestChecks.Check(human, [.. opponents.Select(static id => id.ToString("D"))], out var parsed));
        Assert.Equal(opponents, parsed);

        Assert.Equal(Rejections.OpponentCount, PlaytestRequestChecks.Check(human, default, out var none)!.Reason);
        Assert.Empty(none);
        Assert.Equal(Rejections.MalformedOpponent, PlaytestRequestChecks.Check(human, ["{" + opponents[0] + "}", "x", "y"], out _)!.Reason);

        // Surrounding whitespace is malformed; mixed case is the same identifier.
        string[] padded = [opponents[0] + " ", opponents[1].ToString("D"), opponents[2].ToString("D")];
        Assert.Equal(Rejections.MalformedOpponent, PlaytestRequestChecks.Check(human, [.. padded], out _)!.Reason);
        string[] tabbed = ["\t" + opponents[0], opponents[1].ToString("D"), opponents[2].ToString("D")];
        Assert.Equal(Rejections.MalformedOpponent, PlaytestRequestChecks.Check(human, [.. tabbed], out _)!.Reason);
        var mixed = opponents[0].ToString("D").ToUpperInvariant()[..18] + opponents[0].ToString("D")[18..];
        Assert.Null(PlaytestRequestChecks.Check(human, [mixed, opponents[1].ToString("D"), opponents[2].ToString("D")], out var mixedParsed));
        Assert.Equal(opponents, mixedParsed);
        Assert.Throws<ArgumentOutOfRangeException>(static () => PlaytestRequestChecks.MessageOf("deck_not_found"));
    }
}
