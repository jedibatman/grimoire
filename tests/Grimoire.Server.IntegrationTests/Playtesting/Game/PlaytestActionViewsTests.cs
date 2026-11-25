using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.Server.Features.Playtesting.Internal.Game;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Playtesting.Game;

/// <summary>
/// Legal actions as a seat sees them: the engine's identifiers, inputs, and costs pass through
/// unchanged, and the object name appears only when that seat can see the object.
/// </summary>
public sealed class PlaytestActionViewsTests : IDisposable
{
    private const string Seed = "action-views-seed";

    private readonly ServiceProvider services = PlaytestGameFixtures.NewServices();

    private IPlaytestSession Session => services.GetRequiredService<IPlaytestSession>();

    public void Dispose() => services.Dispose();

    [Fact]
    public void CopiesEveryEngineFieldInOrder()
    {
        var (state, _) = PlaytestDriver.HumanLandPlay(Session, Seed, "breeding-pool", "island");
        var actions = RulesEngine.LegalActions(state.Game, "p1", Viewer.Seat("p1"));

        var views = PlaytestActionViews.Of(actions, RulesEngine.View(state.Game, Viewer.Seat("p1")));

        Assert.Equal(actions.Select(static action => action.Id), views.Select(static view => view.Id));
        Assert.All(actions.Zip(views), static pair =>
        {
            var (action, view) = pair;
            Assert.Equal(action.PlayerId, view.PlayerId);
            Assert.Equal(action.Type, view.Type);
            Assert.Equal(action.Args, view.Args);
            Assert.Equal(action.InputKeys, view.InputKeys);
            Assert.Equal(action.Inputs, view.Inputs);
            Assert.Equal(action.Costs, view.Costs);
        });
    }

    [Fact]
    public void NamesOnlyObjectsTheSeatCanSee()
    {
        var (state, _) = PlaytestDriver.HumanLandPlay(Session, Seed, "breeding-pool", "island");
        var actions = RulesEngine.LegalActions(state.Game, "p1", Viewer.Seat("p1"));
        var play = actions.First(static action => action.Type == "play_land");
        var pass = actions.Single(static action => action.Type == "pass_priority");
        var own = RulesEngine.View(state.Game, Viewer.Seat("p1"));
        var other = RulesEngine.View(state.Game, Viewer.Seat("p2"));

        Assert.NotNull(PlaytestActionViews.Of(play, own).ObjectName);
        Assert.Null(PlaytestActionViews.Of(play, other).ObjectName);
        Assert.Null(PlaytestActionViews.Of(pass, own).ObjectName);

        // A commander in the command zone is public, so every seat sees its name.
        var tapped = Session.ApplyHumanAction(state, play.Id, RulesValue.Map([("pay_life", true)])).Value!;
        tapped = Session.ApplyHumanAction(tapped, PlaytestDriver.HumanAction(Session, tapped, "activate_mana_ability")!.Id, RulesValue.Map([("color", "green")])).Value!;
        var commander = RulesEngine.LegalActions(tapped.Game, "p1", Viewer.Seat("p1")).Single(static action => action.Id.StartsWith("cast_commander", StringComparison.Ordinal));
        Assert.Equal("Simic Envoy", PlaytestActionViews.Of(commander, RulesEngine.View(tapped.Game, Viewer.Seat("p3"))).ObjectName);
        Assert.Equal("Simic Envoy", PlaytestActionViews.Of(commander, RulesEngine.View(tapped.Game, Viewer.Seat("p1"))).ObjectName);
    }

    [Fact]
    public void PublishesBottomHandInputMetadata()
    {
        var session = Session;
        var state = PlaytestDriver.Start(session, PlaytestGameFixtures.Table(Seed));
        state = session.ApplyHumanAction(state, "mulligan", RulesValue.EmptyMap).Value!;
        state = session.AdvanceAi(state, PlaytestStopReasons.StepBudget).State;
        state = session.ApplyHumanAction(state, "mulligan", RulesValue.EmptyMap).Value!;
        state = session.AdvanceAi(state, PlaytestStopReasons.StepBudget).State;

        var view = session.View(state);

        var bottom = Assert.Single(view.LegalActions);
        Assert.Equal("bottom_hand", bottom.Id);
        Assert.Equal(["object_ids"], bottom.InputKeys);
        var input = Assert.Single(bottom.Inputs);
        Assert.Equal("object_ids", input.Key);
        Assert.Equal("object_ids", input.Kind);
        Assert.True(input.Required);
        Assert.Equal(1L, input.Min);
        Assert.Equal(1L, input.Max);
        Assert.Equal(InputVisibility.Controller, input.Visibility);
        Assert.Equal(
            view.Table.Players["p1"].Zones.Hand!.Value.Select(static card => card.Id).Order(StringComparer.Ordinal),
            input.Options.Select(static option => option.Id).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void PublishesCastingAndActivationCosts()
    {
        var session = Session;
        var (state, _) = PlaytestDriver.HumanLandPlay(session, Seed, "forest", "sol-ring");
        state = session.ApplyHumanAction(state, PlaytestDriver.HumanAction(session, state, "play_land", "Forest")!.Id, RulesValue.EmptyMap).Value!;
        var tap = PlaytestDriver.HumanAction(session, state, "activate_mana_ability", "Forest")!;
        var forest = tap.Args.Entries["object_id"];

        var activation = Assert.IsType<ActivationCostRequest>(Assert.Single(tap.Costs));
        Assert.Equal(forest, (RulesValue)activation.ObjectId);
        Assert.Equal(0L, activation.AbilityIndex);
        Assert.True(activation.Tap);
        Assert.False(activation.SacrificeSelf);
        Assert.Null(activation.Mana);
        Assert.Equal(0L, activation.Life);
        Assert.True(activation.Payable);

        state = session.ApplyHumanAction(state, tap.Id, RulesValue.EmptyMap).Value!;
        var ring = PlaytestDriver.HumanAction(session, state, "cast_spell", "Sol Ring")!;
        var casting = Assert.IsType<CostRequest>(Assert.Single(ring.Costs));
        Assert.Equal(Zone.Hand, casting.SourceZone);
        Assert.Equal(1L, casting.Base!.Generic);
        Assert.Equal(1L, casting.Total!.Generic);
        Assert.Empty(casting.Additions);
        Assert.Empty(casting.Reductions);
        Assert.True(casting.Payable);

        var commander = session.View(state).LegalActions.Single(static action => action.Id.StartsWith("cast_commander", StringComparison.Ordinal));
        var commanderCost = Assert.IsType<CostRequest>(Assert.Single(commander.Costs));
        Assert.Equal(Zone.Command, commanderCost.SourceZone);
        Assert.Equal(1L, commanderCost.Base!.Green);
    }
}
