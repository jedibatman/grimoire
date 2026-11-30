using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Mana.ManaTestGames;
using static Grimoire.GameRules.Tests.Engine.Resolution.ResolutionTestGames;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Resolution;

/// <summary>Targets chosen at cast time through the legal actions: one cast action per legal target, and the cast-time target checks.</summary>
public sealed class CastTargetTests
{
    private static readonly ObjectCharacteristics Bolt = SpellWith("Instant", new DamageEffect(3, "any_target", null));
    private static readonly ObjectCharacteristics Murder = SpellWith("Sorcery", new DestroyEffect("creature"));
    private static readonly ObjectCharacteristics Counterspell = SpellWith("Instant", new CounterSpellEffect("spell"));
    private static readonly ObjectCharacteristics Divination = SpellWith("Sorcery", new DrawCardsEffect(2, false, "controller", null));

    private static GameState TargetedSpellGame(string seed) =>
        MainPhase(seed, [Seat("p1", Copies("blank", 8)), Seat("p2", battlefield: [Card("bears", Creature(2, 2), name: "Grizzly Bears")]), Seat("p3"), Seat("p4")]);

    [Fact]
    [Rule("601.2c")]
    [Rule("701.8a")]
    [Rule("120.3a")]
    public void TargetedSpellsOfferOneCastPerLegalTargetAndRejectAnyOther()
    {
        var game = WithHand(TargetedSpellGame("seed-targets-legal"), "p1", Card("bolt", Bolt, name: "Lightning Bolt"), Card("murder", Murder, name: "Murder"));

        var ids = LegalActionIds(game, "p1");
        Assert.Contains("cast:p1:hand:0:target:p2", ids);
        Assert.Contains("cast:p1:hand:0:target:p2:battlefield:0", ids);
        Assert.Contains("cast:p1:hand:1:target:p2:battlefield:0", ids);
        Assert.DoesNotContain("cast:p1:hand:1:target:p3", ids);
        AssertFails(RulesErrorCodes.IllegalActionId, ApplyLegal(game, "p1", "cast:p1:hand:1:target:p3"));

        game = PassRoundLegal(AssertSuccess(ApplyLegal(game, "p1", "cast:p1:hand:1:target:p2:battlefield:0")));

        Assert.Empty(game.Players["p2"].Zones.Battlefield);
        Assert.Equal("p2:battlefield:0", Assert.Single(game.Players["p2"].Zones.Graveyard).Id);
        Assert.Equal(["murder"], CardIds(game.Players["p1"].Zones.Graveyard));

        game = PassRoundLegal(AssertSuccess(ApplyLegal(game, "p1", "cast:p1:hand:0:target:p2")));

        Assert.Equal(37, game.Players["p2"].Life);
    }

    [Fact]
    [Rule("601.2c")]
    public void CastTargetsAreCheckedForShapeTypeAndCount()
    {
        var unsupported = TestCards.Card("land-destruction", characteristics: SpellWith("Sorcery", new DestroyEffect("land")));
        var game = WithHand(TargetedSpellGame("seed-typed-targets-cast"), "p1", Card("bolt", Bolt, name: "Lightning Bolt"), Card("divination", Divination), unsupported);

        var castPlayer = LegalAction(game, "p1", "cast:p1:hand:0:target:p2");
        Assert.Equal(RulesValue.List(RulesValue.Map([("id", "p2"), ("type", "player")])), castPlayer.Args.Entries["targets"]);

        AssertFails(RulesErrorCodes.IllegalTarget, CastWithTargets(game, "p1:hand:0", RulesValue.Map([("id", "p2"), ("type", "object")])));
        AssertFails(RulesErrorCodes.IllegalTarget, CastWithTargets(game, "p1:hand:0", RulesValue.Map([("id", "p2")])));
        AssertFails(RulesErrorCodes.TargetRequired, CastWithTargets(game, "p1:hand:0"));
        AssertFails(RulesErrorCodes.UnexpectedTargets, CastWithTargets(game, "p1:hand:1", RulesValue.Map([("id", "p2"), ("type", "player")])));
        AssertFails(RulesErrorCodes.UnsupportedTargetRequirement, CastWithTargets(game, "p1:hand:2", RulesValue.Map([("id", "p2:battlefield:0"), ("type", "object")])));
        Assert.DoesNotContain(LegalActionIds(game, "p1"), static id => id.StartsWith("cast:p1:hand:2", StringComparison.Ordinal));

        // Target keys are plain strings, so a caller's map is read by key and type name.
        var cast = AssertSuccess(CastWithTargets(game, "p1:hand:0", RulesValue.Map([("type", "player"), ("id", "p2")])));
        Assert.Equal(PlayerTarget("p2"), Assert.Single(Assert.Single(cast.Stack).Payload.Targets));
    }

    [Fact]
    [Rule("601.2c")]
    [Rule("701.6a")]
    public void CounterspellIsOfferedAgainstTheSpellOnTheStack()
    {
        var game = WithHand(MainPhase("seed-counterspell-legal", Seats(Copies("blank", 8))), "p1",
            Card("counterspell", Counterspell, name: "Counterspell"), Card("divination", Divination, name: "Divination"));
        Assert.DoesNotContain(LegalActionIds(game, "p1"), static id => id.StartsWith("cast:p1:hand:0", StringComparison.Ordinal));

        game = AssertSuccess(ApplyLegal(game, "p1", "cast:p1:hand:1"));
        var targetId = Assert.Single(game.Stack).Id;

        Assert.Equal(["cast:p1:hand:0:target:" + targetId, "pass_priority"], LegalActionIds(game, "p1"));

        game = PassRoundLegal(AssertSuccess(ApplyLegal(game, "p1", "cast:p1:hand:0:target:" + targetId)));

        Assert.Empty(game.Stack);
        Assert.Equal(["counterspell", "divination"], CardIds(game.Players["p1"].Zones.Graveyard));
    }

    [Fact]
    [Rule("601.2c")]
    [Rule("121.1")]
    public void SecretRendezvousTargetsOnlyOpponentsAndBothPlayersDraw()
    {
        var bundle = CapabilityBundle(Spell("secret-rendezvous", "Secret Rendezvous", "Sorcery", "{1}{W}{W}", "You and target opponent each draw three cards."));
        var game = MainPhase("seed-secret-rendezvous-legal", [Seat("p1", Copies("secret-rendezvous", 12)), Seat("p2", Copies("secret-rendezvous", 12)), Seat("p3"), Seat("p4")], bundle);
        game = WithPool(game, "p1", new ManaPool { White = 2, Colorless = 1 });
        var handId = game.Players["p1"].Zones.Hand[0].Id;

        var castIds = LegalActionIds(game, "p1").Where(id => id.StartsWith("cast:" + handId + ":", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["cast:" + handId + ":target:p2", "cast:" + handId + ":target:p3", "cast:" + handId + ":target:p4"], castIds);

        var (p1Hand, p2Hand) = (game.Players["p1"].Zones.Hand.Length, game.Players["p2"].Zones.Hand.Length);
        game = PassRoundLegal(AssertSuccess(ApplyLegal(game, "p1", "cast:" + handId + ":target:p2")));

        Assert.Equal((p1Hand - 1 + 3, p2Hand + 3), (game.Players["p1"].Zones.Hand.Length, game.Players["p2"].Zones.Hand.Length));
        Assert.Equal(["secret-rendezvous"], CardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Equal(3, Events(game, GameEventTypes.CardDrawn).Count(static e => e.PlayerId == "p1" && Detail(e, "source") == (RulesValue)"effect"));
    }

    private static RulesResult<GameState> CastWithTargets(GameState game, string objectId, params RulesValue[] targets) =>
        RulesEngine.ApplyAction(game, TestGames.Action("cast-forged", "p1", "cast_spell", RulesValue.Map(
            targets.Length == 0
                ? [("object_id", objectId)]
                : [("object_id", objectId), ("targets", RulesValue.List(targets))])));
}
