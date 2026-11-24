using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Properties.Redaction;

/// <summary>
/// The redaction checks themselves: each one finds what it is meant to find, so a passing property
/// is not a check that cannot fail.
/// </summary>
public sealed class RedactionCheckerTests
{
    [Fact]
    public void TheLeakScanMatchesWholeValuesAndKeysButNotSubstrings()
    {
        const string json = """{"a":"p1:library:12","b":["x","p1:library:1"],"p1:hand:0":{"c":"ability:4:p1:library:1:0"}}""";

        var leaks = LeakScanner.Scan(json, new HashSet<string>(["p1:library:1", "p1:hand:0"], StringComparer.Ordinal));

        Assert.Equal([new Leak("$.b[1]", "p1:library:1"), new Leak("$.p1:hand:0 (key)", "p1:hand:0")], leaks);
    }

    [Fact]
    public void TheLeakScanFindsEveryHiddenCardInTheOmniscientProjection()
    {
        var game = TestGames.New("redaction-checker");
        var hidden = RedactionProperties.HiddenFrom(game, Viewer.Public);
        var expected = game.Players.Values.Sum(static player => player.Zones.Library.Length + player.Zones.Hand.Length);

        var leaks = LeakScanner.Scan(TestGames.Canonical(RulesEngine.View(game, Viewer.Omniscient)), hidden);

        Assert.Equal(expected, hidden.Count);
        Assert.Equal(hidden.Order(StringComparer.Ordinal), leaks.Select(static leak => leak.Identifier).Distinct().Order(StringComparer.Ordinal));
        Assert.Empty(RedactionProperties.Check(game, "created"));
    }

    [Fact]
    public void ASeatsOwnHandIsNotHiddenFromThatSeat()
    {
        var game = TestGames.New("redaction-checker");

        var hidden = RedactionProperties.HiddenFrom(game, Viewer.Seat("p1"));

        Assert.All(game.Players["p1"].Zones.Hand, card => Assert.DoesNotContain(card.Id, hidden));
        Assert.All(game.Players["p2"].Zones.Hand, card => Assert.Contains(card.Id, hidden));
        Assert.All(game.Players["p1"].Zones.Library, card => Assert.Contains(card.Id, hidden));
    }

    [Fact]
    public void ThePermutationKeepsIdentifiersZonesAndCountsAndMovesContents()
    {
        var game = TestGames.New("redaction-checker");
        var library = game.Players["p1"].Zones.Library;

        var (permuted, changed) = HiddenCardPermutation.Rotate(game, "p1", Zone.Library);

        var after = permuted.Players["p1"].Zones.Library;
        Assert.True(changed);
        Assert.Equal(library.Select(static card => (card.Id, card.Zone)), after.Select(static card => (card.Id, card.Zone)));
        Assert.Equal(library.Select(static card => card.CardId).Skip(1).Append(library[0].CardId), after.Select(static card => card.CardId));
        Assert.Equal(game.Players["p1"].Zones.Hand, permuted.Players["p1"].Zones.Hand);
        Assert.NotEqual(TestGames.Canonical(RulesEngine.View(game, Viewer.Omniscient)), TestGames.Canonical(RulesEngine.View(permuted, Viewer.Omniscient)));
        Assert.Equal(RedactionProperties.ProjectionText(game, Viewer.Public), RedactionProperties.ProjectionText(permuted, Viewer.Public));
    }

    [Fact]
    public void AnAllowedPayloadThatShowsAnotherSeatsCardOrTheWrongCardIsReported()
    {
        var game = TestGames.New("redaction-checker");
        var own = game.Players["p1"].Zones.Library[1];
        var other = game.Players["p2"].Zones.Hand[0];
        var search = new GameAction
        {
            Id = "search",
            PlayerId = "p1",
            Type = "activate_ability",
            Inputs =
            [
                new ActionInput
                {
                    Key = "library_card_id",
                    Kind = "library_card",
                    Options = [GameState.CardChoiceOption(own), GameState.CardChoiceOption(other)],
                },
            ],
        };
        var scry = new GameAction
        {
            Id = "pass_priority",
            PlayerId = "p1",
            Type = "pass_priority",
            Inputs =
            [
                new ActionInput
                {
                    Key = "scry_bottom",
                    Kind = "boolean",
                    Options = [new ActionInputOption { Id = "keep_on_top", Value = false, Details = GameState.OneEntryMap("card", RulesValue.Map([("id", own.Id), ("card_id", own.CardId)])) }],
                },
            ],
        };

        var (stripped, shown) = RevealAllowlist.Strip([search, scry]);
        var problems = RedactionProperties.ShownCardProblems(game, "p1", shown).ToArray();

        Assert.DoesNotContain(own.Id, RedactionProperties.ActionsText(stripped), StringComparison.Ordinal);
        Assert.Equal(3, shown.Length);
        Assert.Equal(2, problems.Length);
        Assert.Contains(other.Id + " under search_options, which is not in the seat's own library", problems[0], StringComparison.Ordinal);
        Assert.Contains("for a scry, but it is not the top card", problems[1], StringComparison.Ordinal);
    }

    [Fact]
    public void ARemovedPayloadThatNamesAnotherHiddenObjectIsReported()
    {
        var game = TestGames.New("redaction-checker", TestCards.FixtureSeats, TestCards.FixtureBundle);
        var own = game.Players["p1"].Zones.Library[1];
        var otherHand = game.Players["p2"].Zones.Hand[0];
        var otherLibrary = game.Players["p3"].Zones.Library[0];
        var clean = GameState.CardChoiceOption(own);
        var leaky = clean with
        {
            Details = RulesValue.Map(clean.Details.Entries.SetItem("hand_peek", otherHand.Id).SetItem("library_peek", otherLibrary.Id)),
        };
        static GameAction Search(ActionInputOption option) => new()
        {
            Id = "search",
            PlayerId = "p1",
            Type = "activate_ability",
            Inputs = [new ActionInput { Key = "library_card_id", Kind = "library_card", Options = [option] }],
        };

        var (_, cleanShown) = RevealAllowlist.Strip([Search(clean)]);
        var (_, leakyShown) = RevealAllowlist.Strip([Search(leaky)]);

        Assert.Empty(RedactionProperties.ShownPayloadLeaks(game, "p1", cleanShown));
        Assert.Equal(
            [
                $"the payload removed under search_options names hidden {otherHand.Id} at search search_options.details.hand_peek",
                $"the payload removed under search_options names hidden {otherLibrary.Id} at search search_options.details.library_peek",
            ],
            RedactionProperties.ShownPayloadLeaks(game, "p1", leakyShown));
    }

    [Fact]
    public void ALeakedIdentifierIsReportedWithItsViewerCheckpointAndPath()
    {
        var game = TestGames.New("redaction-checker");
        var engine = RedactionProperties.ViewerSurfaces.Engine;
        var libraryCard = game.Players["p1"].Zones.Library[0].Id;
        var handCard = game.Players["p1"].Zones.Hand[0].Id;
        var leaky = new RedactionProperties.ViewerSurfaces(
            (game, viewer) => viewer.IsSeatOf("p2")
                ? $$"""{"peek":"{{libraryCard}}","view":{{engine.Projection(game, viewer)}}}"""
                : engine.Projection(game, viewer),
            (game, playerId) => playerId == "p2"
                ? engine.SeatActions(game, playerId).Add(TestGames.Action(handCard, playerId, "pass_priority"))
                : engine.SeatActions(game, playerId));

        var failures = RedactionProperties.Check(game, "leaky", leaky);

        Assert.Empty(RedactionProperties.Check(game, "engine", engine));
        Assert.Contains($"[leaky] leak in the seat p2 projection: {libraryCard} at $.peek", failures);
        Assert.Contains(failures, failure => failure.StartsWith($"[leaky] leak in seat p2's legal actions: {handCard} at actions[", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePermutationCheckFindsSurfacesThatDependOnHiddenCardContents()
    {
        var game = TestGames.New("redaction-checker");
        var engine = RedactionProperties.ViewerSurfaces.Engine;

        // Card identifiers are not hidden object identifiers, so only the permutation can catch these.
        static string LibraryContents(GameState game) => string.Join(",", game.Players["p1"].Zones.Library.Select(static card => card.CardId));
        var leaky = new RedactionProperties.ViewerSurfaces(
            (game, viewer) => $$"""{"peek":"{{LibraryContents(game)}}","view":{{engine.Projection(game, viewer)}}}""",
            (game, playerId) => playerId == "p2"
                ? engine.SeatActions(game, playerId).Add(TestGames.Action("peek:" + LibraryContents(game), playerId, "pass_priority"))
                : engine.SeatActions(game, playerId));

        var failures = RedactionProperties.CheckPermutationInvariance(game, "leaky", leaky);

        Assert.Empty(RedactionProperties.CheckPermutationInvariance(game, "engine", engine));
        Assert.Contains("[leaky] p1's library contents were permuted, and the public projection changed", failures);
        Assert.Contains("[leaky] p1's library contents were permuted, and the seat p1 projection changed", failures);
        Assert.Contains("[leaky] p1's library contents were permuted, and seat p2's legal actions changed", failures);
        Assert.All(failures, static failure => Assert.StartsWith("[leaky] p1's library contents were permuted", failure, StringComparison.Ordinal));
        Assert.Empty(LeakScanner.Scan(leaky.Projection(game, Viewer.Public), RedactionProperties.HiddenFrom(game, Viewer.Public)));
    }

    [Fact]
    public void TheRevealAllowlistIsSmallAndEveryEntryHasAReason()
    {
        Assert.Equal(2, RevealAllowlist.Entries.Length);
        Assert.Equal(RevealAllowlist.Entries.Length, RevealAllowlist.Entries.Select(static entry => entry.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.All(RevealAllowlist.Entries, static entry =>
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.Where));
            Assert.False(string.IsNullOrWhiteSpace(entry.Reason));
        });
    }
}
