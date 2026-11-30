using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Mana.ManaTestGames;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Mana;

/// <summary>Mana pools and cost payment: colored and generic spending, restricted mana, and the land-mana-cast flow.</summary>
public sealed class ManaPaymentTests
{
    private static readonly ManaRestriction ArtifactOnly = new("cast_card_type", ["Artifact"]);

    [Fact]
    [Rule("202.1a")]
    [Rule("107.4b")]
    [Rule("601.2h")]
    public void ManaCostPaymentSpendsColoredAndGenericManaDeterministically()
    {
        var pool = ManaPayment.Add(new ManaPool(), new ManaPool { White = 1, Colorless = 2 });

        var paid = AssertSuccess(ManaPayment.Pay(new Cost { White = 1, Generic = 2 }, pool, null));

        Assert.Equal(0, ManaPayment.Total(paid));
        var shortfall = ManaPayment.Pay(new Cost { Blue = 1 }, new ManaPool { White = 1 }, null);
        Assert.Equal((RulesValue)"blue", FailureDetail(RulesErrorCodes.InsufficientMana, shortfall));
    }

    [Fact]
    [Rule("106.6")]
    public void RestrictedManaPaymentRequiresAMatchingSpendContext()
    {
        var pool = ManaPayment.Add(new ManaPool(), new ManaPool
        {
            Colorless = 1,
            Restricted = [new RestrictedMana { Color = ManaColor.Colorless, Amount = 1, Restriction = ArtifactOnly }],
        });
        var cost = new Cost { Generic = 2 };

        var creature = ManaPayment.Pay(cost, pool, ["Creature"]);
        Assert.Equal((RulesValue)"generic", FailureDetail(RulesErrorCodes.InsufficientMana, creature));

        var paid = AssertSuccess(ManaPayment.Pay(cost, pool, ["Artifact"]));
        Assert.Equal(0, ManaPayment.Total(paid));
        Assert.Empty(paid.Restricted);
    }

    [Fact]
    [Rule("305.1")]
    [Rule("605.3")]
    [Rule("601.2h")]
    public void MainPhaseLandPlayAndManaActivationFeedPayableCasting()
    {
        var game = TestGames.WithZone(MainPhase(seed: "seed-mana"), "p1", Zone.Hand,
            TestCards.Card("test-island", "Test Island", new ObjectCharacteristics { IsLand = true, Abilities = [TapFor(Produce("U"))] }),
            TestCards.Card("test-spell", "Test Spell", Spell("{U}")));

        Assert.Equal(["play_land:p1:hand:0", "pass_priority"], LegalActionIds(game, "p1"));
        game = AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0"));
        var land = Assert.Single(game.Players["p1"].Zones.Battlefield);
        Assert.Equal("p1:hand:0", land.Id);
        Assert.False(land.Tapped);

        Assert.Equal(["activate_mana:p1:hand:0:0", "pass_priority"], LegalActionIds(game, "p1"));
        game = AssertSuccess(ApplyLegal(game, "p1", "activate_mana:p1:hand:0:0"));
        Assert.True(Assert.Single(game.Players["p1"].Zones.Battlefield).Tapped);
        Assert.Equal(1, Pool(game, "p1").Blue);

        Assert.Equal(["cast:p1:hand:1", "pass_priority"], LegalActionIds(game, "p1"));
        var cast = LegalAction(game, "p1", "cast:p1:hand:1");
        Assert.Equal(RulesValue.Map([("object_id", "p1:hand:1"), ("source_zone", "hand")]), cast.Args);
        var request = Assert.IsType<CostRequest>(Assert.Single(cast.Costs));
        Assert.Equal(Zone.Hand, request.SourceZone);
        Assert.Equal(new Cost { Blue = 1 }, request.Base);
        Assert.Empty(request.Additions);
        Assert.Empty(request.Reductions);
        Assert.Equal(new Cost { Blue = 1 }, request.Total);
        Assert.True(request.Payable);

        game = AssertSuccess(ApplyLegal(game, "p1", "cast:p1:hand:1"));
        Assert.Equal(0, Pool(game, "p1").Blue);
        Assert.Equal("p1:hand:1", Assert.Single(game.Stack).SourceObjectId);
    }

    [Fact]
    [Rule("106.6")]
    [Rule("605.3")]
    [Rule("601.2h")]
    public void RestrictedProducedManaGatesCastLegalityAndPayment()
    {
        var game = TestGames.WithZone(MainPhase(seed: "seed-restricted"), "p1", Zone.Battlefield,
            TestCards.Card("test-restricted-source", "Test Restricted Source", Permanent([TapFor(Produce("C", restriction: ArtifactOnly))])));
        game = TestGames.WithZone(game, "p1", Zone.Hand,
            TestCards.Card("test-artifact", "Test Artifact", Spell("{1}", "Artifact")),
            TestCards.Card("test-creature", "Test Creature", Spell("{1}", "Creature")));

        game = AssertSuccess(ApplyLegal(game, "p1", "activate_mana:p1:battlefield:0:0"));
        Assert.Equal(1, ManaPayment.Total(Pool(game, "p1")));

        var ids = LegalActionIds(game, "p1");
        Assert.Contains("cast:p1:hand:0", ids);
        Assert.DoesNotContain("cast:p1:hand:1", ids);
        Assert.True(game.CastingCostRequest("p1", Object(game, "p1", Zone.Hand, 0), Zone.Hand)!.Payable);
        Assert.False(game.CastingCostRequest("p1", Object(game, "p1", Zone.Hand, 1), Zone.Hand)!.Payable);

        game = AssertSuccess(ApplyLegal(game, "p1", "cast:p1:hand:0"));
        Assert.Equal(0, ManaPayment.Total(Pool(game, "p1")));
        Assert.Equal("p1:hand:0", Assert.Single(game.Stack).SourceObjectId);
    }

    [Fact]
    [Rule("106.6")]
    public void RestrictedProducedManaMakesOnlyMatchingCastsPayable()
    {
        var restricted = new RestrictedMana { Color = ManaColor.Colorless, Amount = 1, Restriction = ArtifactOnly };
        var game = WithPool(MainPhase(seed: "seed-restricted"), "p1", new ManaPool { Restricted = [restricted] });
        game = TestGames.WithZone(game, "p1", Zone.Hand,
            TestCards.Card("test-artifact", "Test Artifact", Spell("{1}", "Artifact")),
            TestCards.Card("test-creature", "Test Creature", Spell("{1}", "Creature")));

        Assert.True(game.CastingCostRequest("p1", Object(game, "p1", Zone.Hand, 0), Zone.Hand)!.Payable);
        Assert.False(game.CastingCostRequest("p1", Object(game, "p1", Zone.Hand, 1), Zone.Hand)!.Payable);
        Assert.True(game.CastLegal("p1", Object(game, "p1", Zone.Hand, 0), Zone.Hand));
        Assert.False(game.CastLegal("p1", Object(game, "p1", Zone.Hand, 1), Zone.Hand));
    }
}
