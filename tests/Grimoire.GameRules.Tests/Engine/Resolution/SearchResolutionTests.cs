using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Resolution.ResolutionTestGames;

namespace Grimoire.GameRules.Tests.Engine.Resolution;

/// <summary>Library searches at resolution: the found card's own entry rules, and the reasons a search defers.</summary>
public sealed class SearchResolutionTests
{
    private static readonly SearchLibraryToBattlefieldEffect ForestSearch = new(new SearchSelector("land_subtype", ["Forest"]), false, true, null);

    [Fact]
    [Rule("614.1c")]
    [Rule("614.1d")]
    [Rule("701.23a")]
    public void ASearchedLandFollowsItsOwnEntersTappedRules()
    {
        var triome = TestCards.Land("Forest", "Island", "Mountain") with { EntersTapped = true };
        var shock = TestCards.Land("Forest", "Mountain") with { EntersTappedUnless = [new EntersTappedUnlessPaysLifeEffect(2)] };
        var plain = TestCards.Land("Forest");

        // Engine limit: an effect that puts a shock land onto the battlefield would offer its life
        // payment, but no entry choice is modeled on this path, so the shock land enters tapped.
        Assert.True(Found(SearchFor("seed-search-triome", triome)).Tapped);
        Assert.True(Found(SearchFor("seed-search-shock", shock)).Tapped);
        Assert.False(Found(SearchFor("seed-search-plain", plain)).Tapped);
    }

    [Fact]
    [Rule("701.23b")]
    public void ASearchWithoutAChoiceFindsNothingEvenWhenACardMatched()
    {
        var game = SearchFor("seed-search-missing", TestCards.Land("Forest"), selected: null);

        // With no selection, the search finds nothing and the matching land stays in the library (rule 701.23b).
        Assert.Empty(Deferred(game, "search_library_to_battlefield"));
        Assert.Equal("found-land", Assert.Single(game.Players["p1"].Zones.Library).CardId);
        Assert.DoesNotContain(game.Players["p1"].Zones.Battlefield, static card => card.CardId == "found-land");
        var applied = Assert.Single(EffectEvents(game, GameEventTypes.CapabilityEffectApplied, "search_library_to_battlefield"));
        Assert.Equal(RulesValue.Null, Detail(applied, "selected_object_id"));
    }

    [Fact]
    [LibraryContract]
    public void ASearchDefersWhenTheChosenCardLeftTheLibrary()
    {
        var game = SearchFor("seed-search-not-found", TestCards.Land("Forest"), selected: "p1:library:9");

        AssertDeferred(game, DeferredEffectReasons.LibraryCardNotFound);
    }

    [Fact]
    [Rule("701.23a")]
    public void ASearchDefersWhenTheChosenCardDoesNotMatch()
    {
        var game = SearchFor("seed-search-invalid", TestCards.Land("Island"), selected: "p1:library:0");

        AssertDeferred(game, DeferredEffectReasons.InvalidLibraryCard);
        Assert.Single(game.Players["p1"].Zones.Library);
    }

    /// <summary>Casts a Forest search whose library holds one land, chosen by default, and resolves it.</summary>
    private static GameState SearchFor(string seed, ObjectCharacteristics land, string? selected = "p1:library:0")
    {
        var game = MainPhase(seed, Seats(Copies("blank", 8)));
        game = WithHand(game, "p1", Card("forest-search", SpellWith("Sorcery", ForestSearch)));
        game = TestGames.WithZone(game, "p1", Zone.Library, Card("found-land", land));
        return TestGames.PassPriorityRound(Cast(game, "p1", "p1:hand:0", selectedLibraryCardId: selected));
    }

    private static GameObject Found(GameState game)
    {
        Assert.Empty(Deferred(game, "search_library_to_battlefield"));
        return Assert.Single(game.Players["p1"].Zones.Battlefield, static card => card.CardId == "found-land");
    }

    private static void AssertDeferred(GameState game, string reason)
    {
        Assert.Equal((RulesValue)reason, Detail(Assert.Single(Deferred(game, "search_library_to_battlefield")), "reason"));
        Assert.DoesNotContain(game.Players["p1"].Zones.Battlefield, static card => card.CardId == "found-land");
    }
}
