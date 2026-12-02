using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Scenarios;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Capabilities;
using Grimoire.GameRules.Tests.Compilation;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Scenarios;

/// <summary>Scripted scenarios: deterministic replay-verified summaries and typed failures.</summary>
public sealed class ScenarioTests
{
    [Fact]
    public void RunReturnsADeterministicReplayVerifiedSummary()
    {
        var scenario = new Scenario
        {
            SnapshotBundle = ScenarioBundle(),
            Format = Format.Commander,
            Seats = ScenarioSeats(),
            Seed = "scenario-seed",
            Actions = KeepActions(),
            Policy = Scenario.ScriptedPolicy,
            UnsupportedRules = ["combat_shortcuts_not_modeled"],
            Metadata = RulesValue.Map([("name", "opening keep")]),
        };

        var summary = RunSuccessfully(scenario);

        Assert.Equal(GameStatus.Waiting, summary.Status);
        Assert.Equal(4, summary.ActionCount);
        Assert.True(summary.ReplayVerified);
        Assert.Equal(summary.StateHash, summary.ReplayStateHash);
        Assert.Equal(summary.SnapshotDigest, summary.ReplaySnapshotDigest);
        Assert.Equal(RulesContract.EngineVersion, summary.Versions.Engine);
        Assert.Equal(RulesContract.ShuffleAlgorithm, summary.Versions.ShuffleAlgorithm);
        Assert.Matches("^capabilities-[0-9a-f]{64}$", summary.Versions.Capabilities);
        Assert.Equal("rules-v1", summary.Versions.Ruleset);
        Assert.Equal(["missing-card", "unknown"], summary.Unsupported.CardIds);
        Assert.Equal(["missing-card"], summary.Unsupported.MissingCardIds);
        Assert.Equal(["combat_shortcuts_not_modeled"], summary.Unsupported.Rules);
        Assert.True(summary.Unsupported.CatalogInsufficient);
        var p1 = summary.Players["p1"];
        Assert.Equal(40, p1.Life);
        Assert.False(p1.HasLost);
        Assert.Equal(1, p1.LibraryCount);
        Assert.Equal(7, p1.HandCount);
        Assert.Equal(0, p1.BattlefieldCount);
        Assert.Equal(0, p1.GraveyardCount);
        Assert.Equal(1, p1.CommandCount);
        Assert.Equal(RulesValue.FromString("opening keep"), summary.Metadata.Entries["name"]);

        var again = RunSuccessfully(scenario);
        Assert.Equal(summary.StateHash, again.StateHash);
        Assert.Equal(summary.EventCount, again.EventCount);
    }

    [Fact]
    public void RunReportsAFailingScriptedActionByItsIdentity()
    {
        var scenario = new Scenario
        {
            SnapshotBundle = ScenarioBundle(),
            Format = Format.Commander,
            Seats = ScenarioSeats(),
            Seed = "scenario-fail",
            Actions = [TestGames.Action("illegal-draw", "p1", "draw")],
        };

        var error = RunFailing(scenario);

        Assert.Equal(ScenarioErrorCodes.ActionFailed, error.Code);
        Assert.Equal("illegal-draw", error.ActionId);
        Assert.Equal(0, error.ActionIndex);
        Assert.Equal(RulesErrorCodes.SetupPhaseOpen, error.RulesError?.Code);
    }

    [Fact]
    public void AScenarioWithOnlyItsRequiredInputsRunsAndVerifiesItsReplay()
    {
        var scenario = new Scenario
        {
            SnapshotBundle = ScenarioBundle(),
            Format = Format.Commander,
            Seats = ScenarioSeats(),
            Seed = "builder-seed",
            Actions = KeepActions(),
        };

        Assert.Equal("builder-seed", scenario.Seed);
        Assert.Equal(Scenario.ScriptedPolicy, scenario.Policy);
        var summary = RunSuccessfully(scenario);
        Assert.True(summary.ReplayVerified);
        Assert.Empty(summary.Unsupported.Rules);
        Assert.Empty(summary.Metadata.Entries);
    }

    [Fact]
    public void RunReportsCreationInputsThatMakeNoGame()
    {
        var scenario = new Scenario
        {
            SnapshotBundle = ScenarioBundle(),
            Format = Format.Commander,
            Seats = [.. ScenarioSeats().Take(3)],
            Seed = "three-seats",
        };

        var error = RunFailing(scenario);

        Assert.Equal(ScenarioErrorCodes.GameNotCreated, error.Code);
        Assert.Null(error.ActionIndex);
        Assert.Equal(RulesErrorCodes.InvalidCommanderSeatCount, error.RulesError?.Code);
    }

    [Fact]
    public void AnEmptyScriptedActionSlotFailsAsInvalidTrustedInput()
    {
        var scenario = new Scenario
        {
            SnapshotBundle = ScenarioBundle(),
            Format = Format.Commander,
            Seats = ScenarioSeats(),
            Seed = "empty-slot",
            Actions = [TestGames.Action("keep-p1", "p1", "keep_hand"), null!],
        };

        var error = RunFailing(scenario);

        Assert.Equal(ScenarioErrorCodes.ActionFailed, error.Code);
        Assert.Equal(1, error.ActionIndex);
        Assert.Null(error.ActionId);
        Assert.Equal(RulesErrorCodes.InvalidTrustedInput, error.RulesError?.Code);
    }

    [Fact]
    public void AReplayFailureAfterASuccessfulLiveRunKeepsItsReason()
    {
        var scenario = new Scenario
        {
            SnapshotBundle = ScenarioBundle(),
            Format = Format.Commander,
            Seats = ScenarioSeats(),
            Seed = "replay-fails",
            Actions = KeepActions(),
        };

        // The engine is deterministic, so a live run's replay cannot fail; the seam replays a
        // trace whose third action repeats the first keep.
        var result = scenario.Run(static (replay, bundle) =>
            RulesEngine.Replay(replay with { Actions = replay.Actions.SetItem(2, replay.Actions[0]) }, bundle));

        Assert.False(result.IsSuccess);
        Assert.Equal(ScenarioErrorCodes.ReplayFailed, result.Error.Code);
        Assert.Equal(2, result.Error.ActionIndex);
        Assert.Null(result.Error.ActionId);
        Assert.Equal(RulesErrorCodes.OpeningHandAlreadyKept, result.Error.RulesError?.Code);
        Assert.Equal(2, result.Error.RulesError?.ActionIndex);
    }

    [Fact]
    public void BattlefieldCardsCountAndAFullBundleIsNotInsufficient()
    {
        var seats = ScenarioSeats()
            .SetItem(0, ScenarioSeats()[0] with { Library = TestCards.Cards(LibraryFor(2).Select(static id => id.Replace("card-2-", "card-1-", StringComparison.Ordinal))) })
            .SetItem(1, ScenarioSeats()[1] with { Battlefield = TestCards.Cards("unknown") });
        var scenario = new Scenario
        {
            SnapshotBundle = ScenarioBundle(seats),
            Format = Format.Commander,
            Seats = seats,
            Seed = "full-bundle",
        };

        var summary = RunSuccessfully(scenario);

        Assert.Equal(["unknown"], summary.Unsupported.CardIds);
        Assert.Empty(summary.Unsupported.MissingCardIds);
        Assert.False(summary.Unsupported.CatalogInsufficient);
        var p2 = summary.Players["p2"];
        Assert.Equal(40, p2.Life);
        Assert.False(p2.HasLost);
        Assert.Equal(1, p2.LibraryCount);
        Assert.Equal(7, p2.HandCount);
        Assert.Equal(1, p2.BattlefieldCount);
        Assert.Equal(0, p2.GraveyardCount);
        Assert.Equal(1, p2.CommandCount);
    }

    [Fact]
    public void WithoutCapabilitiesEverySeatCardIsMissing()
    {
        var scenario = new Scenario
        {
            SnapshotBundle = ScenarioBundle() with { Capabilities = null },
            Format = Format.Commander,
            Seats = ScenarioSeats(),
            Seed = "no-capabilities",
        };

        var summary = RunSuccessfully(scenario);

        Assert.Equal(36, summary.Unsupported.CardIds.Length);
        Assert.Equal(summary.Unsupported.CardIds, summary.Unsupported.MissingCardIds);
        Assert.True(summary.Unsupported.CatalogInsufficient);
        Assert.Null(summary.Versions.Capabilities);
        Assert.True(summary.ReplayVerified);
    }

    private static ScenarioSummary RunSuccessfully(Scenario scenario)
    {
        var result = scenario.Run();
        Assert.True(result.IsSuccess, result.Error?.Code);
        return result.Summary;
    }

    private static ScenarioError RunFailing(Scenario scenario)
    {
        var result = scenario.Run();
        Assert.False(result.IsSuccess);
        return result.Error;
    }

    /// <summary>
    /// A bundle of a compiled Sol Ring and an unsupported unknown card, plus a bare supported
    /// capability for every seat card except the unknown and missing ones.
    /// </summary>
    private static SnapshotBundle ScenarioBundle(ImmutableArray<Seat>? seats = null)
    {
        var solRing = CapabilityTestSupport.Card("sol-ring", "Sol Ring", "Artifact", ["Artifact"], "{T}: Add {C}{C}.", ["{1}"]);
        var unknown = new CardCapability
        {
            OracleCardId = "unknown",
            Name = "Unknown Card",
            SupportStatus = SupportStatus.Unsupported,
            UnsupportedReasons = [CapabilityUnsupportedReasons.CapabilityNotAuthored],
        };
        var built = CapabilityBundle.FromCapabilities([CompiledTestCards.Capability(solRing), unknown], DateTimeOffset.UnixEpoch);
        var fixtureCardIds = (seats ?? ScenarioSeats())
            .SelectMany(static seat => seat.Library.Concat(seat.Commanders))
            .Select(static card => card.CardId)
            .Where(static id => id is not ("missing-card" or "unknown"));
        var capabilities = built with
        {
            CardsByOracleId = built.CardsByOracleId.SetItems(
                fixtureCardIds.Select(static id => KeyValuePair.Create(id, TestCards.Supported(id, id, [])))),
        };
        return TestCards.Bundle() with { Capabilities = capabilities };
    }

    private static ImmutableArray<GameAction> KeepActions() =>
        [.. Enumerable.Range(1, 4).Select(static index => TestGames.Action("keep-" + PlayerId(index), PlayerId(index), "keep_hand"))];

    private static ImmutableArray<Seat> ScenarioSeats() =>
    [
        .. Enumerable.Range(1, 4).Select(static index => new Seat
        {
            PlayerId = PlayerId(index),
            Library = TestCards.Cards(LibraryFor(index)),
            Commanders = [TestCards.Card("commander-" + index.ToString(CultureInfo.InvariantCulture))],
        }),
    ];

    private static IEnumerable<string> LibraryFor(int index) => index == 1
        ? ["unknown", "missing-card", .. Enumerable.Range(3, 6).Select(static card => "card-1-" + card.ToString(CultureInfo.InvariantCulture))]
        : Enumerable.Range(1, 8).Select(card => "card-" + index.ToString(CultureInfo.InvariantCulture) + "-" + card.ToString(CultureInfo.InvariantCulture));

    private static string PlayerId(int index) => "p" + index.ToString(CultureInfo.InvariantCulture);
}
