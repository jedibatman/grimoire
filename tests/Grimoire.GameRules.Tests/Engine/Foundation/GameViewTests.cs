using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Engine.Foundation;

/// <summary>Viewer projections: hidden zones, counts, and derived permanent characteristics.</summary>
public sealed class GameViewTests
{
    [Fact]
    [Rule("400.2")]
    [Rule("401.2")]
    [Rule("402.3")]
    public void ViewsHideLibrariesAndOtherHandsButShowCounts()
    {
        var game = TestGames.New("seed-1");

        var publicView = RulesEngine.View(game, Viewer.Public);
        var otherSeat = RulesEngine.View(game, Viewer.Seat("p2"));
        var ownSeat = RulesEngine.View(game, Viewer.Seat("p1"));
        var omniscient = RulesEngine.View(game, Viewer.Omniscient);

        Assert.Equal(3, publicView.Players["p1"].Zones.LibraryCount);
        Assert.Equal(7, publicView.Players["p1"].Zones.HandCount);
        Assert.Null(publicView.Players["p1"].Zones.Library);
        Assert.Null(publicView.Players["p1"].Zones.Hand);
        Assert.Null(otherSeat.Players["p1"].Zones.Library);
        Assert.Null(otherSeat.Players["p1"].Zones.Hand);

        Assert.Equal(3, ownSeat.Players["p1"].Zones.LibraryCount);
        Assert.Equal(7, ownSeat.Players["p1"].Zones.Hand?.Length);
        Assert.Null(ownSeat.Players["p1"].Zones.Library);
        Assert.Equal(3, omniscient.Players["p1"].Zones.Library?.Length);
        Assert.Equal(7, omniscient.Players["p2"].Zones.Hand?.Length);

        var command = Assert.Single(omniscient.Players["p1"].Zones.Command);
        Assert.Equal("p1:commander:0", command.CommanderDesignationId);
        Assert.Equal(Zone.Command, command.Zone);

        Assert.Matches("^[0-9a-f]{64}$", game.StateHash);
        Assert.Equal(game.StateHash, publicView.StateHash);
        Assert.Equal(game.Events[^1].Hash, omniscient.LatestEventHash);
        Assert.Null(publicView.LatestEventHash);
        Assert.Null(otherSeat.LatestEventHash);
        Assert.Null(ownSeat.LatestEventHash);
        Assert.Equal(game.Events.Count, publicView.EventCount);
        Assert.Equal("p1", publicView.ActivePlayerId);
    }

    [Fact]
    [LibraryContract]
    public void ViewsAreDeterministicAndAnUnknownSeatSeesThePublicView()
    {
        var first = TestGames.New("seed-1");
        var second = TestGames.New("seed-1");

        foreach (var viewer in new[] { Viewer.Public, Viewer.Seat("p1"), Viewer.Omniscient })
        {
            Assert.Equal(TestGames.Canonical(RulesEngine.View(first, viewer)), TestGames.Canonical(RulesEngine.View(second, viewer)));
        }

        Assert.Equal(TestGames.Canonical(RulesEngine.View(first, Viewer.Public)), TestGames.Canonical(RulesEngine.View(first, Viewer.Seat("p9"))));
    }

    [Fact]
    [Rule("303.4")]
    [Rule("613.1f")]
    [Rule("613.4c")]
    [Rule("702.9")]
    public void PermanentViewsApplyStaticModifiersFromAttachments()
    {
        var game = TestGames.WithZone(
            TestGames.New("seed-modifiers"),
            "p1",
            Zone.Battlefield,
            TestCards.Card("bear", characteristics: TestCards.Creature(2, 2, "Trample")),
            TestCards.Card("aura", characteristics: TestCards.Attachment(TestCards.HostPowerToughness(2, 1), TestCards.HostKeywords("flying"))) with
            {
                AttachedToId = "p1:battlefield:0",
            },
            TestCards.Card("lone-bear", characteristics: TestCards.Creature(2, 2, "Trample", "trample", "Haste")),
            TestCards.Card("broken-aura", characteristics: TestCards.Attachment(TestCards.HostKeywords("flying", "flying"))) with
            {
                AttachedToId = "p1:battlefield:2",
            });

        var battlefield = RulesEngine.View(game, Viewer.Public).Players["p1"].Zones.Battlefield;

        Assert.True(battlefield[0].IsModified);
        Assert.Equal((4L, 3L), (battlefield[0].Power, battlefield[0].Toughness));
        Assert.Equal(["trample", "flying"], battlefield[0].Keywords);

        Assert.False(battlefield[1].IsModified);
        Assert.Null(battlefield[1].Power);

        Assert.False(battlefield[2].IsModified);
        Assert.Equal((2L, 2L), (battlefield[2].Power, battlefield[2].Toughness));
        Assert.Equal(["trample", "haste"], battlefield[2].Keywords);
    }

    [Fact]
    [LibraryContract]
    public void OnlyTheOmniscientViewerSeesWholeStackItems()
    {
        var item = new StackItem
        {
            Id = "stack:0",
            Type = StackItemType.Spell,
            ControllerId = "p1",
            OwnerId = "p1",
            SourceObjectId = "p1:hand:0",
            Payload = new StackPayload
            {
                Targets = [new Target { Id = "p2", Type = TargetType.Player }],
                SelectedLibraryCardId = "p1:library:0",
                XValue = 3,
                ScryBottom = true,
                TargetPlayerId = "p2",
            },
        };
        var game = TestGames.New("seed-stack") with { Stack = [item] };

        var omniscient = Assert.Single(RulesEngine.View(game, Viewer.Omniscient).Stack);
        Assert.Same(item, omniscient.Item);
        Assert.Equal("p1:library:0", omniscient.Item?.Payload.SelectedLibraryCardId);

        foreach (var viewer in new[] { Viewer.Public, Viewer.Seat("p1"), Viewer.Seat("p2") })
        {
            var reduced = Assert.Single(RulesEngine.View(game, viewer).Stack);
            Assert.Null(reduced.Item);
            Assert.Equal(("stack:0", "p1"), (reduced.Id, reduced.ControllerId));
            Assert.Equal(item.Payload.Targets, reduced.Targets);
            Assert.DoesNotContain("p1:library:0", TestGames.Canonical(reduced), StringComparison.Ordinal);
        }
    }
}
