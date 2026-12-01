using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Properties.Redaction;

/// <summary>
/// Scripted games through the untrusted boundary that reach each path where hidden cards move or are
/// looked at: opening hands and mulligans, a library search, a scry, a reveal from hand, a discard
/// from hand, draws, and a turn change. The redaction properties are checked at the start and after
/// every applied action.
/// </summary>
public sealed class RedactionScenarioTests
{
    private static readonly SeatCard Fetch = TestCards.Card("redaction-fetch", "Redaction Fetch", TestCards.Land() with
    {
        TypeLine = "Land",
        Abilities =
        [
            new ActivatedAbility(
                new ActivationCost(true, true, false, null, null, false),
                [new SearchLibraryToBattlefieldEffect(new SearchSelector("basic_land", []), true, true, null)],
                Zone.Battlefield),
        ],
    });

    private static readonly SeatCard Seer = TestCards.Card("redaction-seer", "Redaction Seer", TestCards.Creature(1, 1) with
    {
        IsCastable = true,
        ManaCost = "{U}",
        Abilities = [new TriggeredAbility("enters_battlefield", "self", new ScryEffect(1))],
    });

    private static readonly SeatCard Snarl = TestCards.Card("redaction-snarl", "Redaction Snarl", TestCards.Land("Forest", "Island") with
    {
        EntersTappedUnless = [new EntersTappedUnlessRevealsLandSubtypeEffect(["Forest", "Island"])],
    });

    private static readonly SeatCard Cycler = TestCards.Card("redaction-cycler", "Redaction Cycler", TestCards.Artifact() with
    {
        Abilities =
        [
            new ActivatedAbility(
                new ActivationCost(false, false, true, null, null, false),
                [new DrawCardsEffect(1, false, "controller", null)],
                Zone.Hand),
        ],
    });

    private static readonly SeatCard Insight = TestCards.Card("redaction-insight", "Redaction Insight", new ObjectCharacteristics
    {
        TypeLine = "Sorcery",
        CardTypes = ["Sorcery"],
        IsCastable = true,
        SpellTiming = "sorcery",
        ManaCost = "{U}",
        Effects = [new DrawCardsEffect(2, false, "controller", null)],
    });

    [Fact]
    public void OpeningHandsMulligansAndBottomingKeepEveryHandSecret()
    {
        var run = new ScenarioRun("setup", TestGames.New("redaction-setup"));
        // p1 takes two mulligans, so it owes a card to bottom after the free first one; p3 takes one.
        var mulligansWanted = new Dictionary<string, int>(StringComparer.Ordinal) { ["p1"] = 2, ["p3"] = 1 };
        var mulligansTaken = new Dictionary<string, int>(StringComparer.Ordinal);

        while (run.Game.SetupOpen)
        {
            var (playerId, actions) = SeededWalker.ActingSeat(run.Game) ?? throw new InvalidOperationException("Setup stalled.");
            if (actions.SingleOrDefault(static action => action.Type == "bottom_hand") is { } bottom)
            {
                var input = Assert.Single(bottom.Inputs);
                run.Act(playerId, bottom.Id, ("object_ids", RulesValue.List(input.Options.Take((int)input.Min!.Value).Select(static option => option.Value))));
            }
            else if (mulligansTaken.GetValueOrDefault(playerId) < mulligansWanted.GetValueOrDefault(playerId) && actions.Any(static action => action.Type == "mulligan"))
            {
                mulligansTaken[playerId] = mulligansTaken.GetValueOrDefault(playerId) + 1;
                run.Act(playerId, "mulligan");
            }
            else
            {
                run.Act(playerId, "keep_hand");
            }
        }

        Assert.Equal(mulligansWanted, mulligansTaken);
        Assert.Contains("bottom_hand", run.ActionsTaken);
    }

    [Fact]
    public void ASearchShowsOnlyTheSearcherTheirOwnLibrary()
    {
        var game = MainPhase("redaction-search");
        game = TestGames.WithZone(game, "p1", Zone.Battlefield, Fetch);
        game = TestGames.WithZone(game, "p1", Zone.Hand, Blank("hand-a"), Blank("hand-b"));
        game = TestGames.WithZone(
            game,
            "p1",
            Zone.Library,
            Blank("library-a"),
            TestCards.Card("forest", "Forest", TestCards.BasicLand("Forest")),
            Blank("library-b"),
            TestCards.Card("island", "Island", TestCards.BasicLand("Island")),
            TestCards.Card("swamp", "Swamp", TestCards.BasicLand("Swamp")),
            Blank("library-c"));
        var run = new ScenarioRun("search", game);

        var search = Assert.Single(RulesEngine.LegalActions(run.Game, "p1", Viewer.Seat("p1")), static action => action.Id == "activate:p1:battlefield:0:0");
        var options = Assert.Single(search.Inputs, static input => input.Kind == "library_card").Options;
        Assert.Equal(["p1:library:1", "p1:library:3", "p1:library:4"], options.Select(static option => option.Id));

        run.Act("p1", search.Id, ("library_card_id", "p1:library:3"));
        run.PassRound();

        Assert.Contains(run.Game.Players["p1"].Zones.Battlefield, static card => card.Id == "p1:library:3");
        Assert.Empty(run.Game.Stack);
    }

    [Fact]
    public void AScryShowsOnlyItsControllerTheirTopCard()
    {
        var game = MainPhase("redaction-scry");
        game = TestGames.WithZone(game, "p1", Zone.Hand, Seer, Blank("hand-a"));
        game = TestGames.WithZone(game, "p1", Zone.Library, Blank("library-a"), Blank("library-b"), Blank("library-c"), Blank("library-d"));
        game = game with { ManaPools = game.ManaPools.SetItem("p1", new ManaPool { Blue = 1 }) };
        var run = new ScenarioRun("scry", game);

        run.Act("p1", CastId(run.Game, "p1:hand:0"));
        run.PassRound();

        var pass = Assert.Single(RulesEngine.LegalActions(run.Game, "p1", Viewer.Seat("p1")), static action => action.Type == "pass_priority");
        var shown = Assert.IsType<RulesMap>(Assert.Single(pass.Inputs).Options[0].Details.Entries["card"]);
        Assert.Equal((RulesValue)run.Game.Players["p1"].Zones.Library[0].Id, shown.Entries["id"]);
        var top = run.Game.Players["p1"].Zones.Library[0].Id;

        run.Act("p1", "pass_priority", ("scry_bottom", true));
        run.PassRound(3);

        Assert.Equal(top, run.Game.Players["p1"].Zones.Library[^1].Id);
        Assert.Empty(run.Game.Stack);
    }

    [Fact]
    public void RevealsDiscardsDrawsAndATurnChangeKeepHiddenCardsHidden()
    {
        var game = MainPhase("redaction-reveal");
        game = TestGames.WithZone(
            game,
            "p1",
            Zone.Hand,
            Snarl,
            TestCards.Card("forest", "Forest", TestCards.BasicLand("Forest")),
            Cycler,
            Insight,
            Blank("hand-a"));
        game = game with { ManaPools = game.ManaPools.SetItem("p1", new ManaPool { Blue = 1 }) };
        var run = new ScenarioRun("reveal", game);

        run.Act("p1", "play_land:p1:hand:0", ("reveal_card_id", "p1:hand:1"));
        Assert.Contains(run.Game.Events, static e => e.Type == GameEventTypes.CardRevealed && e.ObjectId == "p1:hand:1");
        Assert.Contains(run.Game.Players["p1"].Zones.Hand, static card => card.Id == "p1:hand:1");

        run.Act("p1", "activate:p1:hand:2:0");
        run.PassRound();
        Assert.Contains(run.Game.Players["p1"].Zones.Graveyard, static card => card.Id == "p1:hand:2");

        run.Act("p1", CastId(run.Game, "p1:hand:3"));
        run.PassRound();
        Assert.Contains(run.Game.Players["p1"].Zones.Graveyard, static card => card.Id == "p1:hand:3");

        // Draw when a draw is due, otherwise pass, and take a combat step's only action with no
        // attackers, until the next player has drawn for their turn.
        for (var step = 0; !(run.Game.ActivePlayerId == "p2" && run.Game.Turn.DrawStepDrawn); step++)
        {
            Assert.True(step < 60, "The turn did not reach the next player's draw.");
            var (playerId, actions) = SeededWalker.ActingSeat(run.Game) ?? throw new InvalidOperationException("No seat can act.");
            var next = actions.FirstOrDefault(static action => action.Type == "draw") ??
                       actions.FirstOrDefault(static action => action.Type == "pass_priority") ??
                       Assert.Single(actions);
            run.Act(playerId, next.Id);
        }

        Assert.Contains("draw", run.ActionsTaken);
    }

    /// <summary>A game past setup in the first player's precombat main phase, with commanders in the command zone.</summary>
    private static GameState MainPhase(string seed)
    {
        ImmutableArray<ImmutableArray<string>> libraries =
        [
            .. Enumerable.Range(1, 4).Select(static seat => Enumerable.Range(1, 14)
                .Select(card => "deck-" + seat.ToString(CultureInfo.InvariantCulture) + "-card-" + card.ToString(CultureInfo.InvariantCulture))
                .ToImmutableArray()),
        ];
        var game = TestGames.CompleteSetup(TestGames.New(seed, TestGames.SeatsWithLibraries(libraries)));
        return TestGames.PassPriorityRound(TestGames.ApplyAll(TestGames.PassPriorityRound(game), TestGames.Action("draw", "p1", "draw")));
    }

    private static SeatCard Blank(string cardId) => TestCards.Card(cardId, cardId, TestCards.Artifact());

    private static string CastId(GameState game, string objectId) =>
        Assert.Single(
            RulesEngine.LegalActions(game, "p1", Viewer.Seat("p1")),
            action => action.Type == "cast_spell" && action.Args.Entries.TryGetValue("object_id", out var id) && id == (RulesValue)objectId).Id;

    /// <summary>A game driven through the untrusted boundary, with the redaction properties checked at each checkpoint.</summary>
    private sealed class ScenarioRun
    {
        private readonly string name;
        private readonly List<string> actionsTaken = [];

        public ScenarioRun(string name, GameState start)
        {
            this.name = name;
            Game = start;
            RedactionProperties.AssertHold(Game, name + ": start");
        }

        public GameState Game { get; private set; }

        public IReadOnlyList<string> ActionsTaken => actionsTaken;

        public void Act(string playerId, string actionId, params (string Key, RulesValue Value)[] args)
        {
            var checkpoint = $"{name}: step {actionsTaken.Count + 1}, {playerId} {actionId}";
            var result = RulesEngine.ApplyLegalAction(
                Game,
                playerId,
                Viewer.Seat(playerId),
                actionId,
                Game.StateHash,
                args.Select(static arg => KeyValuePair.Create(arg.Key, arg.Value)));
            Assert.True(result.IsSuccess, $"{checkpoint}: {result.Error?.Code}");
            Game = result.Value;
            actionsTaken.Add(actionId);
            RedactionProperties.AssertHold(Game, checkpoint);
        }

        /// <summary>The priority player passes, <paramref name="passes"/> times.</summary>
        public void PassRound(int passes = 4)
        {
            for (var pass = 0; pass < passes; pass++)
            {
                Act(Game.PriorityPlayerId ?? throw new InvalidOperationException("No player has priority."), "pass_priority");
            }
        }
    }
}
