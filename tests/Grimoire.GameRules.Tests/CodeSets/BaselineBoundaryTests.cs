using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Mana.ManaTestGames;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.CodeSets;

/// <summary>
/// The named baseline boundaries that had no test of their own: the inert no-maximum-hand-size
/// metadata, and the unsupported costs (a mana cost the engine cannot parse, and a mana ability's
/// land condition without a positive count). The other named boundaries are covered where their
/// behavior lives: the commander zone-replacement blocker (destroy, exile, counter, sweep, and
/// lethal damage), multiple blockers per attacker, single-target-only requirements, unsupported
/// action types and sources, and malformed trusted input.
/// </summary>
public sealed class BaselineBoundaryTests
{
    [Fact]
    public void NoMaximumHandSizeMetadataIsKeptButNoHandSizeRuleRuns()
    {
        var vessel = Snapshot("Thought Vessel", "You have no maximum hand size.\n{T}: Add {C}.", "Artifact", ["Artifact"], manaCost: "{2}");
        var bundle = DerivedBundle(vessel);
        var game = Place(MainPhase(bundle, "seed-codes-hand-size"), bundle, "p1", Zone.Battlefield, TestCards.Card(vessel.OracleCardId));
        game = TestGames.WithZone(game, "p1", Zone.Hand, Enumerable.Range(0, 10).Select(static index => TestCards.Card("hand-card-" + index)));
        var withMetadata = AtStep(game, TurnPhase.Ending, TurnStep.EndStep);
        var withoutMetadata = EditZone(withMetadata, "p1", Zone.Battlefield,
            static card => card with { Characteristics = card.Characteristics with { HasNoMaximumHandSize = false } });
        Assert.True(Assert.Single(withMetadata.Players["p1"].Zones.Battlefield).Characteristics.HasNoMaximumHandSize);

        var kept = TestGames.PassPriorityRound(withMetadata);
        var plain = TestGames.PassPriorityRound(withoutMetadata);

        Assert.Equal(("p2", 10), (kept.ActivePlayerId, kept.Players["p1"].Zones.Hand.Length));
        Assert.Equal(("p2", 10), (plain.ActivePlayerId, plain.Players["p1"].Zones.Hand.Length));
        Assert.True(Assert.Single(kept.Players["p1"].Zones.Battlefield).Characteristics.HasNoMaximumHandSize);
        Assert.Equal(
            plain.Events.Skip(game.Events.Count).Select(TestGames.Canonical),
            kept.Events.Skip(game.Events.Count).Select(TestGames.Canonical));
    }

    [Fact]
    public void AManaCostTheEngineCannotParseIsAnUnsupportedCost()
    {
        var game = TestGames.WithZone(MainPhase(seed: "seed-codes-hybrid-cost"), "p1", Zone.Hand, TestCards.Card("hybrid", "Hybrid Spell", Spell("{W/U}", "Sorcery")));
        game = WithPool(game, "p1", new ManaPool { White = 1, Blue = 1 });

        Assert.DoesNotContain(LegalActionIds(game, "p1"), static id => id.StartsWith("cast:p1:hand:0", StringComparison.Ordinal));
        AssertFails(RulesErrorCodes.UnsupportedManaCost, Cast(game, "p1", "p1:hand:0", "hand"));
    }

    [Fact]
    public void AManaAbilityLandConditionWithoutAPositiveCountIsAnUnsupportedCost()
    {
        var ability = new ManaAbility(new ManaAbilityCost(true, null, null), [Produce("C")], new LandCountCondition(0), []);
        var game = TestGames.WithZone(MainPhase(seed: "seed-codes-land-condition"), "p1", Zone.Battlefield, TestCards.Card("odd-rock", "Odd Rock", Permanent([ability])));

        Assert.DoesNotContain(LegalActionIds(game, "p1"), static id => id.StartsWith("activate_mana:p1:battlefield:0", StringComparison.Ordinal));
        AssertFails(RulesErrorCodes.UnsupportedManaAbilityCondition, ActivateMana(game, "p1", "p1:battlefield:0", 0));
    }
}
