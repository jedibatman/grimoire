using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Engine.Mana;
using Grimoire.GameRules.Tests.Engine.Resolution;
using Grimoire.GameRules.Tests.Properties.Determinism;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Foundation;

/// <summary>
/// Every published zone-change reason is produced by the library and exercised here: the test runs
/// its own scripted scenarios and the seeded determinism walks, and fails naming any reason none of
/// them produced.
/// </summary>
public sealed class ZoneChangeReasonReachabilityTests
{
    [Fact]
    [LibraryContract]
    public void EveryZoneChangeReasonIsProduced()
    {
        var seen = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var game in Scenarios())
        {
            Collect(game, seen);
        }

        foreach (var seed in Enumerable.Range(1, DeterminismWalks.SeedCount))
        {
            Collect(DeterminismWalks.Trace(seed).Walk.Final, seen);
        }

        var missing = Enum.GetValues<ZoneChangeReason>().Where(reason => !seen.Contains(CanonicalNames.Of(reason))).ToArray();
        Assert.True(missing.Length == 0, "ZoneChangeReason members no scenario produced: " + string.Join(", ", missing));
    }

    private static IEnumerable<GameState> Scenarios()
    {
        // A fetch land played, sacrificed, and its search resolved: played, sacrificed, searched.
        var fetch = ManaTestGames.Snapshot(
            "Terramorphic Expanse",
            "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle.");
        var fetchBundle = ManaTestGames.DerivedBundle(fetch);
        var game = ManaTestGames.Place(ManaTestGames.MainPhase(fetchBundle, "seed-reason-fetch"), fetchBundle, "p1", Zone.Hand, TestCards.Card(fetch.OracleCardId));
        game = TestGames.WithZone(game, "p1", Zone.Library, TestCards.Card("basic-island", "Island", TestCards.BasicLand("Island")));
        game = AssertSuccess(ApplyLegal(game, "p1", "play_land:p1:hand:0"));
        game = AssertSuccess(ApplyLegal(game, "p1", "activate:p1:hand:0:0", ("library_card_id", "p1:library:0")));
        yield return ManaTestGames.PassRoundLegal(game);

        // A cycling land discarded from a hand: discarded.
        var cycling = ManaTestGames.Snapshot(
            "Rain-Slicked Copse",
            "({T}: Add {G} or {U}.)\nThis land enters tapped.\nCycling {2} ({2}, Discard this card: Draw a card.)",
            "Land — Forest Island",
            subtypes: ["Forest", "Island"],
            keywords: ["Cycling"]);
        var cyclingBundle = ManaTestGames.DerivedBundle(cycling);
        game = ManaTestGames.Place(ManaTestGames.MainPhase(cyclingBundle, "seed-reason-discard"), cyclingBundle, "p1", Zone.Hand, TestCards.Card(cycling.OracleCardId));
        yield return AssertSuccess(ApplyLegal(ManaTestGames.WithPool(game, "p1", new ManaPool { Colorless = 2 }), "p1", "activate:p1:hand:0:0"));

        // A creature cast and resolved: cast, resolved.
        var bear = TestCards.Card("bear", "Bear", TestCards.Creature(2, 2) with { IsCastable = true });
        game = TestGames.WithZone(ManaTestGames.MainPhase(seed: "seed-reason-cast"), "p1", Zone.Hand, bear);
        yield return ManaTestGames.PassRoundLegal(AssertSuccess(ApplyLegal(game, "p1", "cast:p1:hand:0")));

        // Removal resolved against a creature: destroyed, exiled.
        yield return Removal("seed-reason-destroy", new DestroyEffect("creature"));
        yield return Removal("seed-reason-exile", new ExileEffect("creature", null));

        // A spell countered on the stack: countered.
        var counter = ResolutionTestGames.SpellWith("Instant", new CounterSpellEffect("spell"));
        var draw = ResolutionTestGames.SpellWith("Sorcery", new DrawCardsEffect(1, false, "controller", null));
        game = ResolutionTestGames.MainPhase(
            "seed-reason-counter",
            ResolutionTestGames.Seats(ResolutionTestGames.Copies("blank", 8)));
        game = ResolutionTestGames.WithHand(game, "p1", ResolutionTestGames.Card("counter", counter), ResolutionTestGames.Card("draw", draw));
        game = ResolutionTestGames.Cast(game, "p1", "p1:hand:1");
        game = ResolutionTestGames.Cast(game, "p1", "p1:hand:0", ResolutionTestGames.StackTarget(game.Stack[0].Id));
        yield return TestGames.PassPriorityRound(game);

        // One state-based check: lethal damage, zero toughness, and an Aura whose host died.
        game = TestGames.CompleteSetup(TestGames.New("seed-reason-state-based"));
        game = ResolutionTestGames.WithBattlefield(
            game,
            "p1",
            ResolutionTestGames.Card("damaged", ResolutionTestGames.Creature(2, 2)),
            ResolutionTestGames.Card("zero-toughness", ResolutionTestGames.Creature(1, 0)));
        game = ResolutionTestGames.EditBattlefield(game, "p1", "p1:battlefield:0", static card => card with { Damage = 2 });
        game = ResolutionTestGames.WithBattlefield(game, "p2", ResolutionTestGames.Card("aura", ResolutionTestGames.Aura(), attachedToId: "p1:battlefield:0"));
        yield return game.CheckStateBasedActions();

        // A dead commander returned to the command zone: returned to the command zone.
        game = TestGames.WithZone(ManaTestGames.MainPhase(seed: "seed-reason-commander"), "p1", Zone.Command);
        game = WithBattlefield(
            game,
            "p1",
            [new SeatCard { CardId = "niv", CommanderDesignationId = "p1:commander:0", Characteristics = TestCards.Creature(2, 2) }],
            static card => card with { Damage = 2 });
        yield return AssertSuccess(ApplyLegal(game.CheckStateBasedActions(), "p1", "choose_commander_zone:p1:battlefield:0:command"));

        // Two copies of a legendary creature, one kept: legend rule.
        var legend = TestCards.Card("legend", "Legend", TestCards.Creature(2, 2) with { Supertypes = ["Legendary"] });
        game = WithBattlefield(ManaTestGames.MainPhase(seed: "seed-reason-legend"), "p1", [legend, legend]);
        yield return AssertSuccess(ApplyLegal(game, "p1", "keep_legendary_permanent:p1:battlefield:0"));
    }

    /// <summary>A removal spell cast by p1 and resolved against p2's creature.</summary>
    private static GameState Removal(string seed, CapabilityEffect effect)
    {
        var game = ResolutionTestGames.MainPhase(
            seed,
            [
                ResolutionTestGames.Seat("p1", ResolutionTestGames.Copies("blank", 8)),
                ResolutionTestGames.Seat("p2", battlefield: [ResolutionTestGames.Card("bears", ResolutionTestGames.Creature(2, 2))]),
                ResolutionTestGames.Seat("p3"),
                ResolutionTestGames.Seat("p4"),
            ]);
        game = ResolutionTestGames.WithHand(game, "p1", ResolutionTestGames.Card("removal", ResolutionTestGames.SpellWith("Instant", effect)));
        return ResolutionTestGames.CastAndResolve(game, "p1:hand:0", ResolutionTestGames.ObjectTarget("p2:battlefield:0"));
    }

    private static void Collect(GameState game, SortedSet<string> seen)
    {
        foreach (var gameEvent in game.Events.Where(static gameEvent => gameEvent.Type == GameEventTypes.ObjectZoneChanged))
        {
            seen.Add(Assert.IsType<RulesText>(gameEvent.Details.Entries["reason"]).Value);
        }
    }
}
