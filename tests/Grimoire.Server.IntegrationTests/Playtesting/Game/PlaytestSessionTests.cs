using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Game;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Grimoire.Server.IntegrationTests.Playtesting.Game;

/// <summary>
/// The session port: start, the redacted read models, binding and applying the human's
/// actions, AI advancement and its stop reasons, the diagnostic event, and replay.
/// </summary>
public sealed class PlaytestSessionTests : IDisposable
{
    private const string Seed = "session-seed";

    private readonly TestLogCollectorProvider logs = new();

    private readonly ServiceProvider services;

    public PlaytestSessionTests()
    {
        services = new ServiceCollection()
            .AddLogging(builder => builder.AddProvider(logs))
            .AddPlaytestGame()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    private IPlaytestSession Session => services.GetRequiredService<IPlaytestSession>();

    public void Dispose()
    {
        services.Dispose();
        logs.Dispose();
    }

    [Fact]
    public void RegistersOnePolicyAndOneSessionForTheApp()
    {
        Assert.Same(Session, services.GetRequiredService<IPlaytestSession>());
        Assert.IsType<PlaytestSession>(Session);
        Assert.IsType<OpponentPolicy>(services.GetRequiredService<IPlaytestOpponentPolicy>());
        Assert.Same(services.GetRequiredService<IPlaytestOpponentPolicy>(), services.GetRequiredService<IPlaytestOpponentPolicy>());
    }

    [Fact]
    public void StartsAWaitingGameFromTheTable()
    {
        var table = PlaytestGameFixtures.Table(Seed);

        var state = PlaytestDriver.Start(Session, table);

        Assert.Same(table, state.Table);
        Assert.Equal(PlaytestSessionStatuses.Waiting, state.Status);
        Assert.Empty(state.ActionLog);
        Assert.Empty(state.BoundActions);
        Assert.Null(state.LastStopReason);
        Assert.Equal(RulesEngine.NewGame(table.Bundle, Format.Commander, table.Seats, table.Seed).Value!.StateHash, state.StateHash);
        Assert.Equal(PlaytestTableVersions.AiPolicy, state.AiPolicyVersion);
        Assert.Equal(table.Bundle.Capabilities!.Version, state.CapabilityVersion);
        Assert.Matches("^capabilities-[0-9a-f]{64}$", state.CapabilityVersion);
    }

    [Fact]
    public void RefusesToStartWithoutASeed()
    {
        var started = Session.Start(PlaytestGameFixtures.Table(Seed) with { Seed = string.Empty });

        Assert.Equal("invalid_seed", started.Error!.Code);
    }

    [Fact]
    public void ViewsTheGameAsTheHumanSeat()
    {
        var state = PlaytestDriver.Start(Session, PlaytestGameFixtures.Table(Seed));

        var view = Session.View(state);

        Assert.Equal(PlaytestSessionStatuses.Waiting, view.Status);
        Assert.Equal(state.SessionFingerprint, view.SessionFingerprint);
        Assert.Equal(state.StateHash, view.StateHash);
        Assert.Equal(state.StateHash, view.Table.StateHash);
        Assert.Null(view.StopReason);
        Assert.NotNull(view.Table.Players["p1"].Zones.Hand);
        Assert.All(["p2", "p3", "p4"], seat => Assert.Null(view.Table.Players[seat].Zones.Hand));
        Assert.Equal(["keep_hand", "mulligan"], view.LegalActions.Select(static action => action.Id).Order(StringComparer.Ordinal));
        Assert.All(view.LegalActions, static action => Assert.Equal("p1", action.PlayerId));
    }

    [Fact]
    public void GivesAContextOnlyToAiSeats()
    {
        var state = PlaytestDriver.Start(Session, PlaytestGameFixtures.Table(Seed));

        Assert.Null(Session.AiDecisionContext(state, "p1"));
        Assert.Null(Session.AiDecisionContext(state, "p9"));
        foreach (var seat in new[] { "p2", "p3", "p4" })
        {
            var context = Session.AiDecisionContext(state, seat)!;
            Assert.Equal(seat, context.PlayerId);
            Assert.Equal(Seed, context.Seed);
            Assert.Equal(state.SessionFingerprint, context.SessionFingerprint);
            Assert.Empty(context.PolicySettings.Entries);
            Assert.NotNull(context.Table.Players[seat].Zones.Hand);
            Assert.Empty(context.LegalActions);
        }

        // Opening-hand decisions go in seat order, so p2 decides once p1 keeps.
        var kept = Session.ApplyHumanAction(state, "keep_hand", RulesValue.EmptyMap).Value!;
        var next = Session.AiDecisionContext(kept, "p2")!;
        Assert.All(next.LegalActions, static action => Assert.Equal("p2", action.PlayerId));
        Assert.Equal(["keep_hand", "mulligan"], next.LegalActions.Select(static action => action.Id).Order(StringComparer.Ordinal));
        Assert.Equal(kept.ActionLog.Select(static entry => entry.View("p2")), next.ActionLog);
    }

    [Fact]
    public void RedactsOtherSeatsHiddenCardsFromEveryReadModel()
    {
        var session = Session;
        var table = PlaytestGameFixtures.CustomTable(
            Seed,
            PlaytestDriver.Library("lantern-warden"),
            PlaytestDriver.Library("archive-courier"),
            PlaytestDriver.Library("skyline-gull"),
            PlaytestDriver.Library("ember-imp"));
        var start = PlaytestDriver.Start(session, table);
        var later = PlaytestDriver.Until(session, start, static state => state.ActionLog.Count >= 90);

        foreach (var state in new[] { start, later })
        {
            var view = session.View(state);
            AssertRedacted(state.Game, "p1", view);
            Assert.Contains("Lantern Warden", Strings(view));
            foreach (var seat in new[] { "p2", "p3", "p4" })
            {
                AssertRedacted(state.Game, seat, session.AiDecisionContext(state, seat)!);
            }

            Assert.Contains("Archive Courier", Strings(session.AiDecisionContext(state, "p2")!));
        }
    }

    [Fact]
    public void ShowsPrivateLogMetadataOnlyToItsSeat()
    {
        var entry = new ActionLogEntry(
            0,
            "p2",
            "bottom_hand",
            "bottom_hand",
            "before",
            "after",
            RulesValue.Map([("object_ids", RulesValue.List(["p2:library:4"]))]),
            RulesValue.Map([("actor", "ai")]),
            ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, [KeyValuePair.Create("p2", RulesValue.Map([("bottomed", "p2:library:4")]))]));

        Assert.Equal(RulesValue.Map([("bottomed", "p2:library:4")]), entry.View("p2").Private);
        Assert.Empty(entry.View("p1").Private.Entries);
        Assert.Empty(entry.View(null).Private.Entries);
        Assert.Equal(entry.Public, entry.View("p1").Public);

        var state = PlaytestDriver.Start(Session, PlaytestGameFixtures.Table(Seed));
        state = Session.ApplyHumanAction(state, "keep_hand", RulesValue.EmptyMap).Value!;
        state = Session.AdvanceAi(state, PlaytestStopReasons.StepBudget).State;
        Assert.All(state.ActionLog, static logged => Assert.Empty(logged.PrivateByPlayerId));
        Assert.Equal(state.ActionLog.Select(static logged => logged.View("p1")), Session.View(state).ActionLog);
        Assert.Equal(state.ActionLog.Select(static logged => logged.View("p3")), Session.AiDecisionContext(state, "p3")!.ActionLog);
    }

    [Fact]
    public void BindsOnlyTheHumansCurrentActionsAndDeclaredKeys()
    {
        var session = Session;
        var state = PlaytestDriver.Start(session, PlaytestGameFixtures.Table(Seed));

        var bound = session.BindHumanAction(state, "keep_hand", RulesValue.EmptyMap);
        Assert.Equal("p1", bound.Value!.PlayerId);
        Assert.Equal("keep_hand", bound.Value.Id);

        Assert.Equal("illegal_action_id", session.BindHumanAction(state, "unknown", RulesValue.EmptyMap).Error!.Code);
        Assert.Equal("unexpected_action_args", session.BindHumanAction(state, "keep_hand", RulesValue.Map([("object_ids", RulesValue.List([]))])).Error!.Code);

        // After the human keeps, the next choices belong to the AI seats.
        var kept = session.ApplyHumanAction(state, "keep_hand", RulesValue.EmptyMap).Value!;
        Assert.Empty(session.View(kept).LegalActions);
        Assert.Equal("illegal_action_id", session.BindHumanAction(kept, "keep_hand", RulesValue.EmptyMap).Error!.Code);
        Assert.Equal("illegal_action_id", session.ApplyHumanAction(kept, "keep_hand", RulesValue.EmptyMap).Error!.Code);
    }

    [Fact]
    public void RejectsBottomHandInputOutsideThePublishedOptions()
    {
        var session = Session;
        var state = SecondMulligan(session);
        var hand = session.View(state).Table.Players["p1"].Zones.Hand!.Value;
        RulesMap Bottom(RulesValue value) => RulesValue.Map([("object_ids", value)]);

        Assert.Equal("invalid_bottom_count", Code(session, state, "bottom_hand", RulesValue.EmptyMap));
        Assert.Equal("engine_bound_action_arg", Code(session, state, "bottom_hand", RulesValue.Map([("required_count", 1L)])));
        Assert.Equal("object_not_in_hand", Code(session, state, "bottom_hand", Bottom(RulesValue.List(["p2:library:0"]))));
        Assert.Equal("invalid_bottom_count", Code(session, state, "bottom_hand", Bottom(RulesValue.List([]))));
        Assert.Equal("invalid_bottom_count", Code(session, state, "bottom_hand", Bottom(RulesValue.List([hand[0].Id, hand[1].Id]))));
        Assert.Equal("duplicate_bottom_cards", Code(session, state, "bottom_hand", Bottom(RulesValue.List([hand[0].Id, hand[0].Id]))));
        Assert.Equal("unexpected_action_args", Code(session, state, "bottom_hand", Bottom(hand[0].Id)));
        Assert.True(session.BindHumanAction(state, "bottom_hand", Bottom(RulesValue.List([hand[0].Id]))).IsSuccess);
    }

    [Fact]
    public void RejectsChoicesOutsideTheirOptionsWithTheEngineReason()
    {
        var session = Session;
        var (shock, play) = PlaytestDriver.HumanLandPlay(session, Seed, "breeding-pool", "island");
        Assert.Equal("invalid_pay_life_choice", Code(session, shock, play.Id, RulesValue.Map([("pay_life", "yes")])));
        Assert.True(session.BindHumanAction(shock, play.Id, RulesValue.Map([("pay_life", true)])).IsSuccess);

        var (bog, bogPlay) = PlaytestDriver.HumanLandPlay(session, Seed, "bojuka-bog", "swamp");
        bog = session.ApplyHumanAction(bog, bogPlay.Id, RulesValue.EmptyMap).Value!;
        Assert.Equal("target_player_required", Code(session, bog, "pass_priority", RulesValue.EmptyMap));
        Assert.Equal("invalid_target_player", Code(session, bog, "pass_priority", RulesValue.Map([("target_player_id", "p9")])));
        Assert.True(session.BindHumanAction(bog, "pass_priority", RulesValue.Map([("target_player_id", "p3")])).IsSuccess);
    }

    [Fact]
    public void AppliesTheHumansActionAndLogsItForReplay()
    {
        var session = Session;
        var state = PlaytestDriver.Start(session, PlaytestGameFixtures.Table(Seed));

        var applied = session.ApplyHumanAction(state, "keep_hand", RulesValue.EmptyMap).Value!;

        var entry = Assert.Single(applied.ActionLog);
        Assert.Equal(0, entry.Index);
        Assert.Equal("p1", entry.PlayerId);
        Assert.Equal("keep_hand", entry.ActionId);
        Assert.Equal("keep_hand", entry.ActionType);
        Assert.Equal(state.StateHash, entry.StateHashBefore);
        Assert.Equal(applied.StateHash, entry.StateHashAfter);
        Assert.NotEqual(state.StateHash, applied.StateHash);
        Assert.Empty(entry.EngineInput.Entries);
        Assert.Equal(RulesValue.Map([("result", "applied")]), entry.Public);
        Assert.Equal("keep_hand", Assert.Single(applied.BoundActions).Id);
        Assert.Empty(state.ActionLog);
    }

    [Fact]
    public void LogsTheHumansMappedInput()
    {
        var session = Session;
        var state = SecondMulligan(session);
        var card = session.View(state).Table.Players["p1"].Zones.Hand!.Value[0].Id;
        var input = RulesValue.Map([("object_ids", RulesValue.List([card]))]);

        var applied = session.ApplyHumanAction(state, "bottom_hand", input).Value!;

        Assert.Equal(input, applied.ActionLog[^1].EngineInput);
        Assert.Equal("bottom_hand", applied.BoundActions[^1].Id);
        Assert.DoesNotContain(card, session.View(applied).Table.Players["p1"].Zones.Hand!.Value.Select(static held => held.Id));
    }

    [Fact]
    public void StopsAtOnceWhenTheHumanChoosesNext()
    {
        var state = PlaytestDriver.Start(Session, PlaytestGameFixtures.Table(Seed));

        var advance = Session.AdvanceAi(state, PlaytestStopReasons.StepBudget);

        Assert.Equal(PlaytestStopReasons.HumanChoice, advance.StopReason);
        Assert.Equal(0, advance.Steps);
        Assert.Null(advance.Failure);
        Assert.Equal(state with { LastStopReason = PlaytestStopReasons.HumanChoice }, advance.State);
    }

    [Fact]
    public void StopsAtOnceAtAFinishedGame()
    {
        var session = Session;
        var state = session.ApplyHumanAction(PlaytestDriver.Start(session, PlaytestGameFixtures.Table(Seed)), "keep_hand", RulesValue.EmptyMap).Value!;
        // The rules library ends a game only through its own boundary, so the status is set on a copy.
        var game = state.Game with { };
        typeof(GameState).GetProperty(nameof(GameState.Status))!.SetValue(game, GameStatus.Finished);
        var finished = state with { Game = game };

        var advance = session.AdvanceAi(finished, PlaytestStopReasons.StepBudget);

        Assert.Equal(PlaytestStopReasons.GameOver, advance.StopReason);
        Assert.Equal(0, advance.Steps);
        Assert.Null(advance.Failure);
        Assert.Equal(finished with { LastStopReason = PlaytestStopReasons.GameOver }, advance.State);
    }

    [Fact]
    public void StopsWhenNoSeatOfTheTableHasALegalAction()
    {
        var session = Session;
        var state = PlaytestDriver.Start(session, PlaytestGameFixtures.Table(Seed));
        // At the opening only the human's seat holds a choice, so the AI seats alone have none.
        var aiSeats = state.Table.Assignments.Where(static assignment => assignment.Controller == PlaytestSeatController.Ai).ToImmutableArray();
        Assert.Equal(3, aiSeats.Length);
        var withoutTheHuman = state with { Table = state.Table with { Assignments = aiSeats } };

        var advance = session.AdvanceAi(withoutTheHuman, PlaytestStopReasons.StepBudget);

        Assert.Equal(PlaytestStopReasons.NoLegalActions, advance.StopReason);
        Assert.Equal(0, advance.Steps);
        Assert.Null(advance.Failure);
        Assert.Equal(withoutTheHuman with { LastStopReason = PlaytestStopReasons.NoLegalActions }, advance.State);
    }

    [Fact]
    public void AdvancesTheAiSetupChoicesUntilTheHumanAndReplaysToTheSameHash()
    {
        var session = Session;
        var state = session.ApplyHumanAction(PlaytestDriver.Start(session, PlaytestGameFixtures.Table(Seed)), "keep_hand", RulesValue.EmptyMap).Value!;

        var advance = session.AdvanceAi(state, PlaytestStopReasons.StepBudget);

        Assert.Equal(PlaytestStopReasons.HumanChoice, advance.StopReason);
        Assert.Equal(PlaytestStopReasons.HumanChoice, advance.State.LastStopReason);
        Assert.Equal(3, advance.Steps);
        var ai = advance.State.ActionLog.Skip(1).ToImmutableArray();
        Assert.Equal(["p2", "p3", "p4"], ai.Select(static entry => entry.PlayerId));
        Assert.All(ai, static entry => Assert.Equal(RulesValue.Map([("actor", "ai"), ("reason", "keep_opening_hand"), ("result", "applied")]), entry.Public));
        Assert.All(ai, static entry => Assert.Equal("keep_hand", entry.ActionId));
        Assert.Equal(advance.State.StateHash, session.Replay(advance.State).Value!.StateHash);
    }

    [Fact]
    public void StopsAtTheStepBudgetWhileAnAiChoiceIsPending()
    {
        var session = Session;
        var state = session.ApplyHumanAction(PlaytestDriver.Start(session, PlaytestGameFixtures.Table(Seed)), "keep_hand", RulesValue.EmptyMap).Value!;

        var advance = session.AdvanceAi(state, 2);

        Assert.Equal(PlaytestStopReasons.BudgetExhausted, advance.StopReason);
        Assert.Equal(2, advance.Steps);
        Assert.Equal(["p1", "p2", "p3"], advance.State.ActionLog.Select(static entry => entry.PlayerId));

        var none = session.AdvanceAi(state, 0);
        Assert.Equal(PlaytestStopReasons.BudgetExhausted, none.StopReason);
        Assert.Equal(0, none.Steps);
        Assert.Equal(state.StateHash, none.State.StateHash);

        var rest = session.AdvanceAi(advance.State, 2);
        Assert.Equal(PlaytestStopReasons.HumanChoice, rest.StopReason);
        Assert.Equal(1, rest.Steps);
    }

    [Fact]
    public void KeepsEveryStepBeforeAnAiFailure()
    {
        var policy = new ScriptedPolicy(new OpponentPolicy(), failOnCall: 2, PlaytestRulesErrors.InvalidSeed());
        var session = new PlaytestSession(policy, NullLogger<PlaytestSession>.Instance);
        var state = session.ApplyHumanAction(PlaytestDriver.Start(session, PlaytestGameFixtures.Table(Seed)), "keep_hand", RulesValue.EmptyMap).Value!;

        var advance = session.AdvanceAi(state, PlaytestStopReasons.StepBudget);

        Assert.Equal(PlaytestStopReasons.AiFailed, advance.StopReason);
        Assert.Equal("invalid_seed", advance.Failure!.Code);
        Assert.Equal(1, advance.Steps);
        Assert.Equal(["p1", "p2"], advance.State.ActionLog.Select(static entry => entry.PlayerId));
        Assert.Equal(PlaytestStopReasons.AiFailed, advance.State.LastStopReason);
        Assert.Equal(advance.State.StateHash, session.Replay(advance.State).Value!.StateHash);
    }

    [Fact]
    public void FailsAnAiDecisionTheEngineRefuses()
    {
        var state = Session.ApplyHumanAction(PlaytestDriver.Start(Session, PlaytestGameFixtures.Table(Seed)), "keep_hand", RulesValue.EmptyMap).Value!;
        var unknown = new PlaytestSession(new ScriptedPolicy(decision: context => new PlaytestAiDecision(context.PlayerId, "unknown", "scripted", 0, RulesValue.EmptyMap)), NullLogger<PlaytestSession>.Instance);
        var undeclared = new PlaytestSession(new ScriptedPolicy(decision: context => new PlaytestAiDecision(context.PlayerId, "keep_hand", "scripted", 0, RulesValue.Map([("object_ids", RulesValue.List([]))]))), NullLogger<PlaytestSession>.Instance);

        var refused = unknown.AdvanceAi(state, PlaytestStopReasons.StepBudget);
        Assert.Equal(PlaytestStopReasons.AiFailed, refused.StopReason);
        Assert.Equal("illegal_action_id", refused.Failure!.Code);
        Assert.Equal(0, refused.Steps);
        Assert.Equal(state.StateHash, refused.State.StateHash);

        Assert.Equal("unexpected_action_args", undeclared.AdvanceAi(state, PlaytestStopReasons.StepBudget).Failure!.Code);
    }

    [Fact]
    public void WritesOneDiagnosticEventPerAdvance()
    {
        var session = Session;
        var state = session.ApplyHumanAction(PlaytestDriver.Start(session, PlaytestGameFixtures.Table(Seed)), "keep_hand", RulesValue.EmptyMap).Value!;
        var failing = new PlaytestSession(new ScriptedPolicy(new OpponentPolicy(), failOnCall: 1, PlaytestRulesErrors.InvalidSeed()), services.GetRequiredService<ILogger<PlaytestSession>>());

        session.AdvanceAi(state, 2);
        failing.AdvanceAi(state, 2);

        var events = logs.Entries.Where(static entry => entry.EventId.Id == 2126 && entry.EventId.Name == "PlaytestAiAdvanced").ToImmutableArray();
        Assert.Equal(2, events.Length);
        Assert.Equal("budget_exhausted", events[0].Properties["stopReason"]);
        Assert.Equal(2, events[0].Properties["steps"]);
        Assert.Equal("advanced", events[0].Properties["outcome"]);
        Assert.Equal("none", events[0].Properties["errorCode"]);
        Assert.Equal(PlaytestTableVersions.AiPolicy, events[0].Properties["aiPolicyVersion"]);
        Assert.Equal("ai_failed", events[1].Properties["stopReason"]);
        Assert.Equal("failed", events[1].Properties["outcome"]);
        Assert.Equal("invalid_seed", events[1].Properties["errorCode"]);
        Assert.Equal(0, events[1].Properties["steps"]);
    }

    [Fact]
    public void ReplayRefusesALogThatDoesNotMatchItsHashes()
    {
        var session = Session;
        var state = session.ApplyHumanAction(PlaytestDriver.Start(session, PlaytestGameFixtures.Table(Seed)), "keep_hand", RulesValue.EmptyMap).Value!;
        state = session.AdvanceAi(state, PlaytestStopReasons.StepBudget).State;
        Assert.True(session.Replay(state).IsSuccess);

        var tamperedAfter = state with { ActionLog = state.ActionLog.SetItem(0, state.ActionLog[0] with { StateHashAfter = "tampered" }) };
        var tamperedBefore = state with { ActionLog = state.ActionLog.SetItem(2, state.ActionLog[2] with { StateHashBefore = "tampered" }) };
        var shortLog = state with { BoundActions = state.BoundActions.RemoveAt(3) };
        var otherGame = state with { Game = PlaytestDriver.Start(session, PlaytestGameFixtures.Table(Seed)).Game };

        Assert.Equal("stale_game_state", session.Replay(tamperedAfter).Error!.Code);
        Assert.Equal("stale_game_state", session.Replay(tamperedBefore).Error!.Code);
        Assert.Equal("stale_game_state", session.Replay(shortLog).Error!.Code);
        Assert.Equal("stale_game_state", session.Replay(otherGame).Error!.Code);
    }

    [Fact]
    public void TreatsAnExplicitNullOptionalChoiceAsAbsent()
    {
        var session = Session;
        var (snarl, play) = PlaytestDriver.HumanLandPlay(session, Seed, "vineglimmer-snarl", "forest");
        var revealed = session.ApplyHumanAction(snarl, play.Id, RulesValue.Map([("reveal_card_id", RulesValue.Null)])).Value!;
        Assert.Empty(revealed.ActionLog[^1].EngineInput.Entries);
        Assert.True(PlaytestDriver.Battlefield(session, revealed, "Vineglimmer Snarl").Tapped);

        // The engine itself refuses a null scry choice; the session reads it as no choice.
        var (temple, templePlay) = PlaytestDriver.HumanLandPlay(session, Seed, "temple-of-enlightenment", "island");
        temple = session.ApplyHumanAction(temple, templePlay.Id, RulesValue.EmptyMap).Value!;
        var nullScry = RulesValue.Map([("scry_bottom", RulesValue.Null)]);
        Assert.Equal("invalid_scry_choice", RulesEngine.ApplyLegalAction(temple.Game, "p1", Viewer.Seat("p1"), "pass_priority", temple.StateHash, nullScry.Entries).Error!.Code);
        var passed = session.ApplyHumanAction(temple, "pass_priority", nullScry).Value!;
        Assert.Empty(passed.ActionLog[^1].EngineInput.Entries);

        // A null is still a missing choice for a required input, and still undeclared for an unknown key.
        var (bog, bogPlay) = PlaytestDriver.HumanLandPlay(session, Seed, "bojuka-bog", "swamp");
        bog = session.ApplyHumanAction(bog, bogPlay.Id, RulesValue.EmptyMap).Value!;
        Assert.Equal("target_player_required", Code(session, bog, "pass_priority", RulesValue.Map([("target_player_id", RulesValue.Null)])));
        var start = PlaytestDriver.Start(session, PlaytestGameFixtures.Table(Seed));
        Assert.Equal("unexpected_action_args", Code(session, start, "keep_hand", RulesValue.Map([("object_ids", RulesValue.Null)])));
    }

    [Fact]
    public void RefusesAValueTheEngineWouldAcceptButNoOptionPublishes()
    {
        var session = Session;
        var (state, play) = PlaytestDriver.HumanLandPlay(session, Seed, "command-tower", "forest");
        state = session.ApplyHumanAction(state, play.Id, RulesValue.EmptyMap).Value!;
        var tap = PlaytestDriver.HumanAction(session, state, "activate_mana_ability", "Command Tower")!;
        var shorthand = RulesValue.Map([("color", "G")]);
        Assert.DoesNotContain(tap.Inputs.Single().Options, static option => Equals(option.Value, (RulesValue)"G"));
        Assert.True(RulesEngine.ApplyLegalAction(state.Game, "p1", Viewer.Seat("p1"), tap.Id, state.StateHash, shorthand.Entries).IsSuccess);

        Assert.Equal("unexpected_action_args", Code(session, state, tap.Id, shorthand));
        Assert.Equal("invalid_mana_color", Code(session, state, tap.Id, RulesValue.Map([("color", "purple")])));
        Assert.True(session.ApplyHumanAction(state, tap.Id, RulesValue.Map([("color", "green")])).IsSuccess);
    }

    [Fact]
    public void BuildsEachRulesErrorWithItsEngineCode()
    {
        var state = PlaytestDriver.Start(Session, PlaytestGameFixtures.Table(Seed));

        Assert.Equal("stale_game_state", PlaytestRulesErrors.StaleGameState(state.Game).Code);
        Assert.Equal("unexpected_action_args", PlaytestRulesErrors.UnexpectedActionArgs(state.Game, "p1", "keep_hand").Code);
        Assert.Equal("illegal_action_id", PlaytestRulesErrors.IllegalActionId().Code);
        Assert.Equal("invalid_seed", PlaytestRulesErrors.InvalidSeed().Code);
    }

    private static PlaytestSessionState SecondMulligan(IPlaytestSession session)
    {
        var state = PlaytestDriver.Start(session, PlaytestGameFixtures.Table(Seed));
        state = session.ApplyHumanAction(state, "mulligan", RulesValue.EmptyMap).Value!;
        state = session.AdvanceAi(state, PlaytestStopReasons.StepBudget).State;
        state = session.ApplyHumanAction(state, "mulligan", RulesValue.EmptyMap).Value!;
        return session.AdvanceAi(state, PlaytestStopReasons.StepBudget).State;
    }

    private static string? Code(IPlaytestSession session, PlaytestSessionState state, string actionId, RulesMap input)
    {
        var bound = session.BindHumanAction(state, actionId, input);
        var applied = session.ApplyHumanAction(state, actionId, input);
        Assert.Equal(bound.Error?.Code, applied.Error?.Code);
        return bound.Error?.Code;
    }

    /// <summary>
    /// Fails when a read model for <paramref name="viewer"/> holds an object identifier, card
    /// identifier, or card name that exists only in another seat's hand or library.
    /// </summary>
    private static void AssertRedacted(GameState game, string viewer, object readModel)
    {
        var all = RulesEngine.View(game, Viewer.Omniscient);
        var hidden = all.Players
            .Where(player => player.Key != viewer)
            .SelectMany(static player => (player.Value.Zones.Hand ?? []).Concat(player.Value.Zones.Library ?? []))
            .ToImmutableArray();
        Assert.NotEmpty(hidden);
        var visible = Strings(RulesEngine.View(game, Viewer.Public))
            .Concat(Strings(all.Players[viewer].Zones))
            .ToHashSet(StringComparer.Ordinal);
        var secrets = hidden
            .SelectMany(static card => new[] { card.Id, card.CardId, card.Name ?? string.Empty })
            .Where(secret => secret.Length > 0 && !visible.Contains(secret))
            .ToHashSet(StringComparer.Ordinal);
        Assert.NotEmpty(secrets);

        var leaked = Strings(readModel).Where(secrets.Contains).Distinct(StringComparer.Ordinal).ToImmutableArray();
        Assert.True(leaked.IsEmpty, $"{viewer} sees hidden values: {string.Join(", ", leaked)}");
    }

    /// <summary>Every string reachable from <paramref name="root"/> through public properties and collections.</summary>
    private static ImmutableArray<string> Strings(object root)
    {
        var found = ImmutableArray.CreateBuilder<string>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        void Walk(object? value)
        {
            switch (value)
            {
                case null:
                    return;
                case string text:
                    found.Add(text);
                    return;
                case Enum or ValueType when value.GetType().IsPrimitive || value is Enum or decimal or DateTimeOffset or DateTime:
                    return;
            }

            var type = value.GetType();
            if (!type.IsValueType && !seen.Add(value))
            {
                return;
            }

            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>) &&
                (bool)type.GetProperty(nameof(ImmutableArray<int>.IsDefault))!.GetValue(value)!)
            {
                return;
            }

            if (value is IEnumerable items)
            {
                foreach (var item in items)
                {
                    Walk(item);
                }

                return;
            }

            if (type.Namespace?.StartsWith("Grimoire", StringComparison.Ordinal) != true &&
                !(type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>)))
            {
                return;
            }

            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetIndexParameters().Length == 0)
                {
                    Walk(property.GetValue(value));
                }
            }
        }

        Walk(root);
        return found.ToImmutable();
    }

    /// <summary>A policy that delegates or decides by script, and fails on one call.</summary>
    private sealed class ScriptedPolicy(
        IPlaytestOpponentPolicy? inner = null,
        int failOnCall = 0,
        RulesError? failure = null,
        Func<PlaytestAiDecisionContext, PlaytestAiDecision>? decision = null) : IPlaytestOpponentPolicy
    {
        private int calls;

        public RulesResult<PlaytestAiDecision> Choose(PlaytestAiDecisionContext context)
        {
            calls++;
            if (calls == failOnCall)
            {
                return RulesResult.Failure<PlaytestAiDecision>(failure!);
            }

            return decision is not null ? RulesResult.Success(decision(context)) : inner!.Choose(context);
        }
    }
}
