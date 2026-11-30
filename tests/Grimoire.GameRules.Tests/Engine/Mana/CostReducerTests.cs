using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Mana.ManaTestGames;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Mana;

/// <summary>Static cost reducers: artifact and Aura scopes, controller-only reach, and capability-derived reducers.</summary>
public sealed class CostReducerTests
{
    private static readonly CostReductionEffect ArtifactReducer = new("controller_artifact_spells", 1);
    private static readonly CostReductionEffect AuraReducer = new("controller_aura_spells", 1);

    [Fact]
    [Rule("601.2f")]
    public void StaticArtifactCostReducersGateCastLegalityAndPayment()
    {
        var game = TestGames.WithZone(MainPhase(seed: "seed-reducer"), "p1", Zone.Battlefield,
            TestCards.Card("etherium-sculptor", "Etherium Sculptor", TestCards.Creature(1, 2) with { CardTypes = ["Artifact", "Creature"], Effects = [ArtifactReducer] }));
        game = TestGames.WithZone(game, "p2", Zone.Battlefield,
            TestCards.Card("opponent-sculptor", "Opponent Sculptor", Permanent([], [ArtifactReducer])));
        game = WithPool(TestGames.WithZone(game, "p1", Zone.Hand,
            TestCards.Card("test-artifact", "Test Artifact", Spell("{3}", "Artifact")),
            TestCards.Card("test-creature", "Test Creature", Spell("{3}", "Creature"))), "p1", new ManaPool { Colorless = 2 });

        var artifact = game.CastingCostRequest("p1", Object(game, "p1", Zone.Hand, 0), Zone.Hand)!;
        Assert.Equal(new Cost { Generic = 3 }, artifact.Base);
        var reduction = Assert.Single(artifact.Reductions);
        Assert.Equal(("cost_reduction", "controller_artifact_spells", "p1:battlefield:0", "etherium-sculptor", 1L),
            (reduction.Type, reduction.Scope, reduction.SourceObjectId, reduction.SourceCardId, reduction.Generic));
        Assert.Equal(new Cost { Generic = 2 }, artifact.Total);
        Assert.True(artifact.Payable);
        var creature = game.CastingCostRequest("p1", Object(game, "p1", Zone.Hand, 1), Zone.Hand)!;
        Assert.Equal(new Cost { Generic = 3 }, creature.Base);
        Assert.Empty(creature.Reductions);
        Assert.Equal(new Cost { Generic = 3 }, creature.Total);
        Assert.False(creature.Payable);

        var ids = LegalActionIds(game, "p1");
        Assert.Contains("cast:p1:hand:0", ids);
        Assert.DoesNotContain("cast:p1:hand:1", ids);
        game = AssertSuccess(ApplyLegal(game, "p1", "cast:p1:hand:0"));
        Assert.Equal(0, ManaPayment.Total(Pool(game, "p1")));
        Assert.Equal("p1:hand:0", Assert.Single(game.Stack).SourceObjectId);
    }

    [Fact]
    [Rule("601.2f")]
    public void StaticAuraCostReducersGateCastLegalityAndPayment()
    {
        var game = TestGames.WithZone(MainPhase(seed: "seed-aura-reducer"), "p1", Zone.Battlefield,
            TestCards.Card("transcendent-envoy", "Transcendent Envoy", TestCards.Creature(1, 2) with { CardTypes = ["Enchantment", "Creature"], Effects = [AuraReducer] }));
        game = TestGames.WithZone(game, "p2", Zone.Battlefield,
            TestCards.Card("opponent-envoy", "Opponent Envoy", Permanent([], [AuraReducer])));
        game = WithPool(TestGames.WithZone(game, "p1", Zone.Hand,
            TestCards.Card("test-aura", "Test Aura", Spell("{3}", "Enchantment") with { Subtypes = ["Aura"] }),
            TestCards.Card("test-enchantment", "Test Enchantment", Spell("{3}", "Enchantment")),
            TestCards.Card("test-artifact", "Test Artifact", Spell("{3}", "Artifact"))), "p1", new ManaPool { Colorless = 2 });

        var aura = game.CastingCostRequest("p1", Object(game, "p1", Zone.Hand, 0), Zone.Hand)!;
        var reduction = Assert.Single(aura.Reductions);
        Assert.Equal(("controller_aura_spells", "p1:battlefield:0", "transcendent-envoy", 1L),
            (reduction.Scope, reduction.SourceObjectId, reduction.SourceCardId, reduction.Generic));
        Assert.Equal(new Cost { Generic = 2 }, aura.Total);
        Assert.True(aura.Payable);
        foreach (var index in new[] { 1, 2 })
        {
            var request = game.CastingCostRequest("p1", Object(game, "p1", Zone.Hand, index), Zone.Hand)!;
            Assert.Empty(request.Reductions);
            Assert.Equal(new Cost { Generic = 3 }, request.Total);
            Assert.False(request.Payable);
        }

        var ids = LegalActionIds(game, "p1");
        Assert.Contains("cast:p1:hand:0", ids);
        Assert.DoesNotContain("cast:p1:hand:1", ids);
        Assert.DoesNotContain("cast:p1:hand:2", ids);
        game = AssertSuccess(ApplyLegal(game, "p1", "cast:p1:hand:0"));
        Assert.Equal(0, ManaPayment.Total(Pool(game, "p1")));
        Assert.Equal("p1:hand:0", Assert.Single(game.Stack).SourceObjectId);
    }

    [Fact]
    [Rule("601.2f")]
    [Rule("702.9")]
    public void CapabilityDerivedEnthusiasticMechanautFliesAndReducesArtifactSpells()
    {
        var mechanaut = Snapshot("Enthusiastic Mechanaut", "Flying\nArtifact spells you cast cost {1} less to cast.", "Artifact Creature — Goblin Artificer",
            ["Artifact", "Creature"], ["Goblin", "Artificer"], "{U}{R}", ["Flying"], "2", "2");
        var bundle = DerivedBundle(mechanaut);
        var castable = WithPool(Place(MainPhase(bundle, "seed-enthusiastic-mechanaut"), bundle, "p1", Zone.Hand, TestCards.Card("enthusiastic-mechanaut")),
            "p1", new ManaPool { Blue = 1, Red = 1 });
        Assert.True(castable.CastLegal("p1", Object(castable, "p1", Zone.Hand, 0), Zone.Hand));

        var game = Place(MainPhase(bundle, "seed-enthusiastic-mechanaut"), bundle, "p1", Zone.Battlefield, TestCards.Card("enthusiastic-mechanaut"));
        var characteristics = Object(game, "p1", Zone.Battlefield, 0).Characteristics;
        Assert.Equal("Enthusiastic Mechanaut", characteristics.Capability!.Name);
        Assert.Equal([new KeywordAbility("flying")], characteristics.Abilities);
        Assert.Equal(["flying"], characteristics.Keywords);
        Assert.True(characteristics.IsCreature);
        Assert.Equal((2L, 2L), (characteristics.Power!.Value, characteristics.Toughness!.Value));
        Assert.Equal([new CreatureCharacteristicsEffect("2", "2"), ArtifactReducer], characteristics.Effects);

        game = WithPool(TestGames.WithZone(game, "p1", Zone.Hand,
            TestCards.Card("test-artifact", "Test Artifact", Spell("{2}", "Artifact")),
            TestCards.Card("test-creature", "Test Creature", Spell("{2}", "Creature"))), "p1", new ManaPool { Colorless = 1 });
        var artifact = game.CastingCostRequest("p1", Object(game, "p1", Zone.Hand, 0), Zone.Hand)!;
        var reduction = Assert.Single(artifact.Reductions);
        Assert.Equal(("controller_artifact_spells", "p1:battlefield:0", "enthusiastic-mechanaut", 1L),
            (reduction.Scope, reduction.SourceObjectId, reduction.SourceCardId, reduction.Generic));
        Assert.Equal(new Cost { Generic = 1 }, artifact.Total);
        Assert.True(artifact.Payable);
        var creature = game.CastingCostRequest("p1", Object(game, "p1", Zone.Hand, 1), Zone.Hand)!;
        Assert.Empty(creature.Reductions);
        Assert.Equal(new Cost { Generic = 2 }, creature.Total);
        Assert.False(creature.Payable);
        Assert.True(game.CastLegal("p1", Object(game, "p1", Zone.Hand, 0), Zone.Hand));
        Assert.False(game.CastLegal("p1", Object(game, "p1", Zone.Hand, 1), Zone.Hand));
    }

    [Fact]
    [Rule("601.2f")]
    [Rule("702.9")]
    public void CapabilityDerivedTranscendentEnvoyFliesAndReducesAuraSpells()
    {
        var envoy = Snapshot("Transcendent Envoy", "Flying\nAura spells you cast cost {1} less to cast.", "Enchantment Creature — Griffin",
            ["Enchantment", "Creature"], ["Griffin"], "{1}{W}", ["Flying"], "1", "2");
        var bundle = DerivedBundle(envoy);
        var castable = WithPool(Place(MainPhase(bundle, "seed-transcendent-envoy"), bundle, "p1", Zone.Hand, TestCards.Card("transcendent-envoy")),
            "p1", new ManaPool { White = 1, Colorless = 1 });
        Assert.True(castable.CastLegal("p1", Object(castable, "p1", Zone.Hand, 0), Zone.Hand));

        var game = Place(MainPhase(bundle, "seed-transcendent-envoy"), bundle, "p1", Zone.Battlefield, TestCards.Card("transcendent-envoy"));
        var characteristics = Object(game, "p1", Zone.Battlefield, 0).Characteristics;
        Assert.Equal("Transcendent Envoy", characteristics.Capability!.Name);
        Assert.Equal(["flying"], characteristics.Keywords);
        Assert.Equal([new CreatureCharacteristicsEffect("1", "2"), AuraReducer], characteristics.Effects);

        game = WithPool(TestGames.WithZone(game, "p1", Zone.Hand,
            TestCards.Card("simple-aura", "Simple Aura", Spell("{2}", "Enchantment") with { Subtypes = ["Aura"] })), "p1", new ManaPool { Colorless = 1 });
        var aura = game.CastingCostRequest("p1", Object(game, "p1", Zone.Hand, 0), Zone.Hand)!;
        var reduction = Assert.Single(aura.Reductions);
        Assert.Equal(("controller_aura_spells", "transcendent-envoy", 1L), (reduction.Scope, reduction.SourceCardId, reduction.Generic));
        Assert.Equal(new Cost { Generic = 1 }, aura.Total);
        Assert.True(aura.Payable);
    }
}
