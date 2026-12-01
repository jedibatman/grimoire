using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Engine.Foundation;

/// <summary>Game creation: seat validation, zones, the seeded shuffle, opening hands, and setup bookkeeping.</summary>
public sealed class GameCreationTests
{
    [Fact]
    [Rule("103.5")]
    [Rule("903.7")]
    [Rule("903.8")]
    public void NewGameRequiresFourCommanderSeatsAndInitializesSetupBookkeeping()
    {
        var tooFew = RulesEngine.NewGame(TestGames.Bundle, Format.Commander, [new Seat { PlayerId = "p1" }, new Seat { PlayerId = "p2" }], "seed-short");
        Assert.False(tooFew.IsSuccess);
        Assert.Equal(RulesErrorCodes.InvalidCommanderSeatCount, tooFew.Error.Code);
        Assert.Equal(RulesValue.FromInt64(2), tooFew.Error.Detail);

        var game = TestGames.New("seed-setup");

        Assert.Equal(SetupPhase.Mulligans, game.Setup.Phase);
        Assert.Equal("p1", game.Setup.StartingPlayerId);
        Assert.False(game.Setup.MultiplayerFirstDrawSkipped);
        Assert.Equal(4, game.Commander.Tax.Count);
        Assert.Equal(["p1", "p2", "p3", "p4"], game.Commander.Damage.Keys);
        Assert.Equal(7, game.Players["p1"].Zones.Hand.Length);
        Assert.Equal(3, game.Players["p1"].Zones.Library.Length);
    }

    [Fact]
    [Rule("903.5b")]
    public void NewGameRejectsCommandersDuplicatedInLibraries()
    {
        var seats = TestGames.SeatsWithLibraries(["island", "niv"], ["forest"], [], []);

        var result = RulesEngine.NewGame(TestGames.Bundle, Format.Commander, seats, "seed-5");

        Assert.False(result.IsSuccess);
        Assert.Equal(RulesErrorCodes.CommanderInLibrary, result.Error.Code);
        Assert.Equal(RulesValue.Map([("player_id", "p1"), ("card_id", "niv")]), result.Error.Detail);
        Assert.Equal(RulesEngine.NewGame(TestGames.Bundle, Format.Commander, seats, "seed-5").Error, result.Error);
    }

    [Fact]
    [LibraryContract]
    public void NewGameIsDeterministicForASeedAndShufflesBySeed()
    {
        var first = TestGames.New("seed-1");
        var second = TestGames.New("seed-1");
        var other = TestGames.New("seed-other");

        Assert.Equal(first.StateHash, second.StateHash);
        Assert.NotSame(first.Events[0], second.Events[0]);
        Assert.Equal(first.Events, second.Events);
        Assert.Equal(first.Players["p1"].Zones.Library, second.Players["p1"].Zones.Library);
        Assert.NotEqual(first.StateHash, other.StateHash);

        var started = Assert.Single(first.Events);
        Assert.Equal(GameEventTypes.GameStarted, started.Type);
        Assert.Equal(CanonicalHash.ExtendChain(CanonicalHash.InitialChain, started.Hash), first.EventChain);
        Assert.Equal(
            ["format", "opening_hand_size", "seed", "snapshot_digest", "turn_order"],
            started.Details.Entries.Keys);
    }

    [Fact]
    [Rule("103.8")]
    [Rule("503.1")]
    [Rule("903.6")]
    [Rule("903.7")]
    public void NewGameStartsAtTheFirstUpkeepWithTheFirstSeatActive()
    {
        var game = TestGames.New("seed-start");

        Assert.Equal(GameStatus.Waiting, game.Status);
        Assert.Equal(new TurnState { Number = 1, Phase = TurnPhase.Beginning, Step = TurnStep.Upkeep }, game.Turn);
        Assert.Equal(["p1", "p2", "p3", "p4"], game.TurnOrder);
        Assert.Equal("p1", game.ActivePlayerId);
        Assert.Equal("p1", game.PriorityPlayerId);
        Assert.Equal(TestGames.Bundle.Digest(), game.SnapshotDigest);
        Assert.All(game.Players.Values, static player => Assert.Equal(40, player.Life));

        var command = Assert.Single(game.Players["p1"].Zones.Command);
        Assert.Equal("p1:commander:0", command.CommanderDesignationId);
        Assert.Equal("Niv-Mizzet, Parun", command.Name);
        Assert.Equal(Zone.Command, command.Zone);
        Assert.All(game.Players["p1"].Zones.Hand, static card => Assert.Equal(Zone.Hand, card.Zone));
    }

    [Fact]
    [LibraryContract]
    public void NewGameRejectsAnEmptySeedAndANonCommanderFormat()
    {
        var emptySeed = RulesEngine.NewGame(TestGames.Bundle, Format.Commander, TestGames.Seats, "");
        Assert.Equal(RulesErrorCodes.InvalidSeed, emptySeed.Error?.Code);

        var otherFormat = RulesEngine.NewGame(TestGames.Bundle, Format.Commander with { Name = "standard" }, TestGames.Seats, "seed");
        Assert.Equal(RulesErrorCodes.InvalidTrustedInput, otherFormat.Error?.Code);
    }

    [Fact]
    [LibraryContract]
    public void NewGameRejectsDuplicatePlayersAndCommanderDesignations()
    {
        var seats = TestGames.Seats;

        var duplicatePlayer = RulesEngine.NewGame(TestGames.Bundle, Format.Commander, seats.SetItem(1, seats[1] with { PlayerId = "p1" }), "seed");
        Assert.Equal(RulesErrorCodes.DuplicatePlayerId, duplicatePlayer.Error?.Code);

        var designated = seats[1] with { Commanders = [TestCards.Card("tymna") with { CommanderDesignationId = "p1:commander:0" }] };
        var duplicateDesignation = RulesEngine.NewGame(TestGames.Bundle, Format.Commander, seats.SetItem(1, designated), "seed");
        Assert.Equal(RulesErrorCodes.DuplicateCommanderDesignationId, duplicateDesignation.Error?.Code);
    }

    [Fact]
    [Rule("208.1")]
    [Rule("305.1")]
    [Rule("305.8")]
    public void SeatCharacteristicsMergeOverTheCardCapability()
    {
        var bundle = TestCards.Bundle(
            TestCards.BasicLandCapability("forest", "Forest", "G"),
            TestCards.CreatureCapability("grizzly-bears", "Grizzly Bears", "{1}{G}", 2, 2),
            TestCards.Unsupported("mystery", "Mystery", "unknown_effect"));
        var seats = TestGames.Seats.SetItem(0, TestGames.Seats[0] with
        {
            Battlefield =
            [
                TestCards.Card("forest"),
                TestCards.Card("grizzly-bears"),
                TestCards.Card("grizzly-bears", characteristics: new ObjectCharacteristics { Power = 5 }),
                TestCards.Card("mystery"),
            ],
        });

        var battlefield = TestGames.New("seed-merge", seats, bundle).Players["p1"].Zones.Battlefield;

        Assert.True(battlefield[0].Characteristics.IsLand);
        Assert.True(battlefield[0].Characteristics.IsBasicLand);
        Assert.False(battlefield[0].Characteristics.IsCastable);
        Assert.Equal(SupportStatus.Supported, battlefield[0].Characteristics.CapabilitySupportStatus);

        Assert.True(battlefield[1].Characteristics.IsCreature);
        Assert.True(battlefield[1].Characteristics.IsCastable);
        Assert.Equal("{1}{G}", battlefield[1].Characteristics.ManaCost);
        Assert.Equal((2L, 2L), (battlefield[1].Characteristics.Power, battlefield[1].Characteristics.Toughness));

        Assert.Equal((5L, 2L), (battlefield[2].Characteristics.Power, battlefield[2].Characteristics.Toughness));

        Assert.Equal(SupportStatus.Unsupported, battlefield[3].Characteristics.CapabilitySupportStatus);
        Assert.Equal(["unknown_effect"], battlefield[3].Characteristics.UnsupportedReasons);
    }

    [Fact]
    [LibraryContract]
    public void AdvanceUntilChoiceKeepsFinishedGamesFinished()
    {
        var game = TestGames.New("seed-finished");
        var finished = game with { Status = GameStatus.Finished };

        var advanced = RulesEngine.AdvanceUntilChoice(finished, 10);
        Assert.True(advanced.IsSuccess);
        Assert.Same(finished, advanced.Value);
        Assert.Empty(RulesEngine.LegalActions(finished, "p1", Viewer.Seat("p1")));
        Assert.Equal(RulesErrorCodes.StepBudgetExhausted, RulesEngine.AdvanceUntilChoice(game, 0).Error?.Code);
    }

    [Fact]
    [LibraryContract]
    public void LegalActionsAreEmptyForAnotherSeatOrAnUnknownPlayer()
    {
        var game = TestGames.New("seed-viewer");

        Assert.Empty(RulesEngine.LegalActions(game, "p1", Viewer.Seat("p2")));
        Assert.Empty(RulesEngine.LegalActions(game, "p1", Viewer.Public));
        Assert.Empty(RulesEngine.LegalActions(game, "p1", Viewer.Omniscient));
        Assert.Empty(RulesEngine.LegalActions(game, "p9", Viewer.Seat("p9")));
    }

    [Fact]
    [Rule("103.3")]
    public void TheSeedDecidesLibraryOrderAndShufflesAwayFromDeckOrder()
    {
        var deck = TestCards.FixtureDecks[0];
        var seats = TestGames.Seats.SetItem(0, TestGames.Seats[0] with { Library = deck });
        ImmutableArray<string> OrderOf(GameState game) =>
        [
            .. game.Players["p1"].Zones.Hand.Concat(game.Players["p1"].Zones.Library)
                .Select(static card => card.Id.Split(':')[^1]),
        ];

        var first = OrderOf(TestGames.New("seed-a", seats));
        var second = OrderOf(TestGames.New("seed-b", seats));
        var inDeckOrder = Enumerable.Range(0, deck.Length).Select(static index => index.ToString(System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(first, OrderOf(TestGames.New("seed-a", seats)));
        Assert.NotEqual(first, second);
        Assert.NotEqual(inDeckOrder, first);
        Assert.NotEqual(inDeckOrder, second);
    }

    [Fact]
    [Rule("903.7")]
    public void SeatsWithoutPlayerIdsAreNumberedAndSeatLifeOverridesTheFormat()
    {
        var seats = TestGames.Seats
            .Select(static seat => seat with { PlayerId = null, Life = null })
            .ToImmutableArray();
        seats = seats.SetItem(2, seats[2] with { Life = 25 });

        var game = TestGames.New("seed-defaults", seats);

        Assert.Equal(["p1", "p2", "p3", "p4"], game.TurnOrder);
        Assert.Equal([40L, 40L, 25L, 40L], game.TurnOrder.Select(playerId => game.Players[playerId].Life));
        Assert.Equal("p3:commander:0", Assert.Single(game.Players["p3"].Zones.Command).CommanderDesignationId);
    }

    [Fact]
    [LibraryContract]
    public void MalformedSeatsAreInvalidTrustedInput()
    {
        var seats = TestGames.Seats;
        ImmutableArray<Seat>[] malformed =
        [
            seats.SetItem(1, null!),
            seats.SetItem(1, seats[1] with { PlayerId = "" }),
            seats.SetItem(1, seats[1] with { Library = default }),
            seats.SetItem(1, seats[1] with { Commanders = [TestCards.Card("")] }),
            seats.SetItem(1, seats[1] with { Battlefield = [null!] }),
        ];

        Assert.All(malformed, invalid =>
            Assert.Equal(RulesErrorCodes.InvalidTrustedInput, RulesEngine.NewGame(TestGames.Bundle, Format.Commander, invalid, "seed").Error?.Code));
    }

    [Fact]
    [LibraryContract]
    public void StringsThatAreNotValidUtf16AreInvalidTrustedInputAtEntry()
    {
        // A lone high surrogate, a lone low surrogate, and a reversed pair.
        ImmutableArray<string> malformed = ["\ud800", "\udc00", "a\ud800b", "b\udc00\ud800"];
        Assert.All(malformed, AssertInvalidAtEntry);
    }

    private static void AssertInvalidAtEntry(string malformed)
    {
        var seats = TestGames.Seats;
        var bundle = TestGames.Bundle;
        var library = seats[1].Library;
        (SnapshotBundle Bundle, ImmutableArray<Seat> Seats, string Seed)[] inputs =
        [
            (bundle, seats, "seed-" + malformed),
            (bundle, seats.SetItem(1, seats[1] with { PlayerId = "p2" + malformed }), "seed"),
            (bundle, seats.SetItem(1, seats[1] with { Library = library.SetItem(0, library[0] with { Name = malformed }) }), "seed"),
            (bundle, seats.SetItem(1, seats[1] with { Library = library.SetItem(0, library[0] with { CardId = malformed }) }), "seed"),
            (bundle with { Catalog = new CatalogManifest { Version = malformed } }, seats, "seed"),
        ];

        Assert.All(inputs, input =>
            Assert.Equal(RulesErrorCodes.InvalidTrustedInput, RulesEngine.NewGame(input.Bundle, Format.Commander, input.Seats, input.Seed).Error?.Code));

        var game = TestGames.New("seed-replay-utf16");
        var replay = RulesEngine.ReplayFromGame(game, []);
        Assert.Equal(
            RulesErrorCodes.InvalidTrustedInput,
            RulesEngine.Replay(replay, bundle with { Banlist = new BanlistManifest { Version = malformed } }).Error?.Code);
        Assert.Throws<ArgumentException>(() => (bundle with { Banlist = new BanlistManifest { Version = malformed } }).Digest());
    }

    [Fact]
    [LibraryContract]
    public void SameSeedShufflesAreStableAcrossGames()
    {
        ImmutableArray<string> LibraryOf(GameState game) => [.. game.Players["p2"].Zones.Library.Select(static card => card.CardId)];

        Assert.Equal(LibraryOf(TestGames.New("seed-stable")), LibraryOf(TestGames.New("seed-stable")));
    }

    [Fact]
    [Rule("103.3")]
    [Rule("103.5")]
    public void CreationAndMulligansOrderEachLibraryByAscendingShuffleRankForTheirScope()
    {
        const string seed = "seed-rank-order";
        var deck = TestCards.FixtureDecks[0];
        var seats = TestGames.Seats.SetItem(0, TestGames.Seats[0] with { Library = deck });
        ImmutableArray<string> HandThenLibrary(GameState game) =>
            [.. game.Players["p1"].Zones.Hand.Concat(game.Players["p1"].Zones.Library).Select(static card => card.Id)];

        // The rank is computed here from the format's definition, not through the library's shuffle.
        static ImmutableArray<string> ByRank(IEnumerable<string> objectIds, string scope) =>
        [
            .. objectIds
                .Select(id => (Rank: Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes($"[\"shuffle\",\"{seed}\",\"{scope}\",\"p1\",\"{id}\"]"))), Id: id))
                .OrderBy(static entry => entry.Rank, StringComparer.Ordinal)
                .ThenBy(static entry => entry.Id, StringComparer.Ordinal)
                .Select(static entry => entry.Id),
        ];

        var created = TestGames.New(seed, seats);
        var dealt = HandThenLibrary(created);
        Assert.Equal(deck.Length, dealt.Length);
        Assert.Equal(ByRank(dealt, "setup"), dealt);

        // A declared mulligan is taken once every seat has declared.
        var mulliganed = TestGames.ApplyAll(
            created,
            TestGames.Action("mulligan", "p1", "mulligan"),
            TestGames.Action("keep_hand", "p2", "keep_hand"),
            TestGames.Action("keep_hand", "p3", "keep_hand"),
            TestGames.Action("keep_hand", "p4", "keep_hand"));
        Assert.Single(mulliganed.Events, static gameEvent => gameEvent.Type == GameEventTypes.MulliganTaken);
        var redealt = HandThenLibrary(mulliganed);
        Assert.Equal(ByRank(dealt, "mulligan:1"), redealt);
        Assert.NotEqual(dealt, redealt);
    }
}
