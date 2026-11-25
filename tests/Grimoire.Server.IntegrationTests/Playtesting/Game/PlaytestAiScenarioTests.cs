using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.Server.Features.Playtesting.Internal.Game;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Playtesting.Game;

/// <summary>
/// AI decisions in real positions built from one-card libraries: an optional reveal it cannot
/// make, scry choices it leaves alone, and a cycling activation it passes through.
/// </summary>
public sealed class PlaytestAiScenarioTests : IDisposable
{
    private static readonly RulesMap PassedQuietly = RulesValue.Map([("actor", "ai"), ("reason", "pass_no_useful_action"), ("result", "applied")]);

    private readonly ServiceProvider services = PlaytestGameFixtures.NewServices();

    private IPlaytestSession Session => services.GetRequiredService<IPlaytestSession>();

    private IPlaytestOpponentPolicy Policy => services.GetRequiredService<IPlaytestOpponentPolicy>();

    public void Dispose() => services.Dispose();

    [Fact]
    public void PlaysARevealLandTappedWhenItHasNothingToReveal()
    {
        var session = Session;
        var state = PlaytestDriver.Until(session, Start("reveal-seed", PlaytestDriver.Library("vineglimmer-snarl")), static state => Last(state, "p2", "play_land") is not null);

        var entry = Last(state, "p2", "play_land")!;
        Assert.StartsWith("play_land:p2:", entry.ActionId, StringComparison.Ordinal);
        Assert.Empty(entry.EngineInput.Entries);
        Assert.Equal(RulesValue.Map([("actor", "ai"), ("reason", "play_available_land"), ("result", "applied")]), entry.Public);
        var snarl = Assert.Single(session.View(state).Table.Players["p2"].Zones.Battlefield);
        Assert.Equal("Vineglimmer Snarl", snarl.Card.Name);
        Assert.True(snarl.Card.Tapped);
    }

    [Fact]
    public void PassesAScryTriggerKeepingTheTopCard()
    {
        var session = Session;
        var played = PlaytestDriver.Until(session, Start("scry-seed", PlaytestDriver.Library("temple-of-malady")), static state => Last(state, "p2", "play_land") is not null);
        var top = Library(played, "p2")[0];
        var pass = session.AiDecisionContext(played, "p2")!.LegalActions.Single(static action => action.Type == "pass_priority");
        Assert.Contains(pass.Inputs, static input => input.Key == "scry_bottom" && !input.Required);

        var resolved = PlaytestDriver.Until(session, played, static state => Public(state).Stack.IsEmpty);

        var entry = resolved.ActionLog.Skip(played.ActionLog.Count).First(static entry => entry.PlayerId == "p2");
        Assert.Equal("pass_priority", entry.ActionId);
        Assert.Empty(entry.EngineInput.Entries);
        Assert.Equal(PassedQuietly, entry.Public);
        Assert.Equal(top, Library(resolved, "p2")[0]);
        Assert.Equal(Library(played, "p2").Length, Library(resolved, "p2").Length);
    }

    [Fact]
    public void PassesAnActivatedScryKeepingTheTopCard()
    {
        // The human builds to four spare mana and a ready Campus; the policy then decides its pass.
        var session = Session;
        var table = PlaytestGameFixtures.CustomTable(
            "campus-4",
            [("quandrix-campus", 10), ("forest", 20), ("sol-ring", 10)],
            PlaytestDriver.Library("archive-courier"),
            PlaytestDriver.Library("skyline-gull"),
            PlaytestDriver.Library("ember-imp"));
        var ready = PlaytestDriver.Until(
            session,
            PlaytestDriver.Start(session, table),
            state => PlaytestDriver.HumanAction(session, state, "activate_ability", "Quandrix Campus") is not null,
            actionLimit: 400,
            human: CampusBuilder);
        var activated = session.ApplyHumanAction(ready, PlaytestDriver.HumanAction(session, ready, "activate_ability", "Quandrix Campus")!.Id, RulesValue.EmptyMap).Value!;
        var top = Library(activated, "p1")[0];
        var pass = PlaytestDriver.HumanAction(session, activated, "pass_priority")!;
        Assert.Contains(pass.Inputs, static input => input.Key == "scry_bottom" && !input.Required);

        var decision = Policy.Choose(PlaytestDriver.HumanContext(session, activated, pass)).Value!;
        Assert.Equal("pass_no_useful_action", decision.Reason);
        Assert.Empty(decision.InputArgs.Entries);
        var passed = session.ApplyHumanAction(activated, decision.ActionId, decision.InputArgs).Value!;
        var resolved = PlaytestDriver.Until(session, passed, static state => Public(state).Stack.IsEmpty);

        Assert.Equal(top, Library(resolved, "p1")[0]);
        Assert.Equal(Library(activated, "p1").Length, Library(resolved, "p1").Length);
    }

    [Fact]
    public void CyclesFromHandAndPassesThroughTheDraw()
    {
        var session = Session;
        var cycled = PlaytestDriver.Until(
            session,
            Start("cycling-3", [("forest", 20), ("sol-ring", 10), ("rain-slicked-copse", 10)]),
            static state => Last(state, "p2", "activate_ability") is not null);
        var activation = Last(cycled, "p2", "activate_ability")!;
        Assert.Equal(RulesValue.Map([("actor", "ai"), ("reason", "activate_supported_ability"), ("result", "applied")]), activation.Public);
        var before = Public(cycled).Players["p2"].Zones;
        Assert.Contains(before.Graveyard, static card => card.Name == "Rain-Slicked Copse");
        Assert.False(Public(cycled).Stack.IsEmpty);

        var resolved = PlaytestDriver.Until(session, cycled, static state => Public(state).Stack.IsEmpty);

        var pass = resolved.ActionLog.Skip(cycled.ActionLog.Count).First(static entry => entry.PlayerId == "p2");
        Assert.Equal("pass_priority", pass.ActionId);
        Assert.Empty(pass.EngineInput.Entries);
        Assert.Equal(PassedQuietly, pass.Public);
        var after = Public(resolved).Players["p2"].Zones;
        Assert.Equal(before.HandCount + 1, after.HandCount);
        Assert.Equal(before.LibraryCount - 1, after.LibraryCount);
    }

    /// <summary>
    /// The human's plan for a Campus activation: play a Campus first and other lands after it,
    /// cast Sol Ring, and tap its other mana sources while a Sol Ring waits in hand or the
    /// Campus stands untapped.
    /// </summary>
    private static (string ActionId, RulesMap Input)? CampusBuilder(PlaytestPlayerView view)
    {
        var actions = view.LegalActions;
        var zones = view.Table.Players["p1"].Zones;
        var campus = zones.Battlefield.FirstOrDefault(static permanent => permanent.Card.Name == "Quandrix Campus");
        var lands = actions.Where(static action => action.Type == "play_land").ToImmutableArray();
        if (!lands.IsEmpty)
        {
            var land = lands.FirstOrDefault(action => (action.ObjectName == "Quandrix Campus") == (campus is null)) ?? lands[0];
            return (land.Id, RulesValue.EmptyMap);
        }

        if (actions.FirstOrDefault(static action => action.Type == "cast_spell" && action.ObjectName == "Sol Ring") is { } ring)
        {
            return (ring.Id, RulesValue.EmptyMap);
        }

        var wantMana = zones.Hand!.Value.Any(static card => card.Name == "Sol Ring") || campus is { Card.Tapped: false };
        return wantMana && actions.FirstOrDefault(static action => action.Type == "activate_mana_ability" && action.ObjectName != "Quandrix Campus") is { } tap
            ? (tap.Id, RulesValue.EmptyMap)
            : null;
    }

    /// <summary>A table with <paramref name="p2"/> as <c>p2</c>'s library and one inert card for every other seat.</summary>
    private PlaytestSessionState Start(string seed, ImmutableArray<(string Card, int Count)> p2) =>
        PlaytestDriver.Start(Session, PlaytestGameFixtures.CustomTable(
            seed,
            PlaytestDriver.Library("lantern-warden"),
            p2,
            PlaytestDriver.Library("skyline-gull"),
            PlaytestDriver.Library("ember-imp")));

    private static ActionLogEntry? Last(PlaytestSessionState state, string playerId, string type) =>
        state.ActionLog.LastOrDefault(entry => entry.PlayerId == playerId && entry.ActionType == type);

    private static GameView Public(PlaytestSessionState state) => RulesEngine.View(state.Game, Viewer.Public);

    /// <summary>A seat's library in order, read from the whole game for the assertion only.</summary>
    private static ImmutableArray<string> Library(PlaytestSessionState state, string playerId) =>
        [.. RulesEngine.View(state.Game, Viewer.Omniscient).Players[playerId].Zones.Library!.Value.Select(static card => card.Id)];
}
