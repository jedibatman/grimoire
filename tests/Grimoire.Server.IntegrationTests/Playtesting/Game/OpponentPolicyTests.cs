using System.Collections.Immutable;
using System.Reflection;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.Server.Features.Playtesting.Internal.Game;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Playtesting.Game.PolicyShapes;

namespace Grimoire.Server.IntegrationTests.Playtesting.Game;

/// <summary>
/// The opponent policy's score table, input derivations, and tie-breaks. Contexts come from a
/// real session so the table projection is real; actions are either harvested from a fixture
/// position or hand-built when only their option shape matters.
/// </summary>
public sealed class OpponentPolicyTests : IDisposable
{
    private const string Seed = "policy-seed";

    private static readonly ImmutableArray<string> OtherSeeds = ["other-seed-1", "other-seed-2", "other-seed-3", "other-seed-4"];

    private readonly ServiceProvider services = PlaytestGameFixtures.NewServices();

    private IPlaytestSession Session => services.GetRequiredService<IPlaytestSession>();

    private IPlaytestOpponentPolicy Policy => services.GetRequiredService<IPlaytestOpponentPolicy>();

    public void Dispose() => services.Dispose();

    [Theory]
    [InlineData("keep_hand", 1_000L, "keep_opening_hand")]
    [InlineData("draw", 900L, "draw_required_card")]
    [InlineData("play_land", 800L, "play_available_land")]
    [InlineData("activate_mana_ability", 700L, "develop_mana")]
    [InlineData("activate_ability", 550L, "activate_supported_ability")]
    [InlineData("cast_spell", 600L, "cast_supported_spell")]
    [InlineData("pass_priority", 0L, "pass_no_useful_action")]
    [InlineData("assign_combat_damage", 450L, "assign_combat_damage")]
    [InlineData("begin_combat", -1L, "unknown_action_type")]
    public void ScoresEachActionTypeWithoutInputs(string type, long score, string reason)
    {
        var decision = Choose(Action(type + ":p2:x", type));

        Assert.Equal("p2", decision.PlayerId);
        Assert.Equal(type + ":p2:x", decision.ActionId);
        Assert.Equal(score, decision.Score);
        Assert.Equal(reason, decision.Reason);
        Assert.Empty(decision.InputArgs.Entries);
    }

    [Fact]
    public void ScoresCommanderCastsAboveOtherSpells()
    {
        var decision = Choose(Action("cast:p2:library:4", "cast_spell"), Action("cast_commander:p2:0", "cast_spell"));

        Assert.Equal("cast_commander:p2:0", decision.ActionId);
        Assert.Equal(650L, decision.Score);
        Assert.Equal("cast_commander", decision.Reason);
    }

    [Theory]
    [InlineData("declare_attackers", "decline_attacks", "attackers")]
    [InlineData("declare_blockers", "decline_blocks", "blockers")]
    public void DeclinesCombatDeclarationsWithAnEmptyList(string type, string reason, string key)
    {
        var decision = Choose(Action(type, type));

        Assert.Equal(450L, decision.Score);
        Assert.Equal(reason, decision.Reason);
        Assert.Equal(RulesValue.Map([(key, RulesValue.List([]))]), decision.InputArgs);
    }

    [Fact]
    public void TakesTheHighestScoreWhateverTheOrder()
    {
        ImmutableArray<PlaytestActionView> actions =
        [
            Action("pass_priority", "pass_priority"),
            Action("activate_mana:p2:0:0", "activate_mana_ability"),
            Action("play_land:p2:1", "play_land"),
            Action("cast:p2:2", "cast_spell"),
            Action("draw", "draw"),
        ];

        Assert.Equal("draw", Choose(actions).ActionId);
        Assert.Equal("draw", Choose([.. actions.Reverse()]).ActionId);
        Assert.Equal("play_land:p2:1", Choose([.. actions.Where(static action => action.Type != "draw")]).ActionId);
    }

    [Fact]
    public void BreaksScoreTiesBySeededRankOfSeatAndActionId()
    {
        ImmutableArray<PlaytestActionView> lands = [.. Enumerable.Range(0, 8).Select(static index => Action($"play_land:p2:library:{index}", "play_land"))];
        var context = Context(lands);
        var expected = lands.MinBy(action => SeededRank.Compute(Seed, "p2", action.Id), StringComparer.Ordinal)!.Id;

        Assert.Equal(expected, Choose(lands).ActionId);
        Assert.Equal(expected, Choose([.. lands.Reverse()]).ActionId);
        Assert.Equal(SeededRank.Compute(Seed, "p2", expected), OpponentPolicy.Rank(context, expected));

        // Another seed or seat ranks the same actions differently.
        var winners = OtherSeeds
            .Select(seed => Policy.Choose(context with { Seed = seed }).Value!.ActionId)
            .Append(Policy.Choose(context with { PlayerId = "p3" }).Value!.ActionId)
            .ToImmutableArray();
        Assert.Contains(winners, winner => winner != expected);
        Assert.All(
            OtherSeeds,
            seed => Assert.Equal(
                lands.MinBy(action => SeededRank.Compute(seed, "p2", action.Id), StringComparer.Ordinal)!.Id,
                Policy.Choose(context with { Seed = seed }).Value!.ActionId));
    }

    /// <summary>
    /// The policy has no score for the legend-rule keep, so both keeps tie at the unknown-type
    /// score and the seeded rank picks one the same way whatever order the actions come in.
    /// </summary>
    [Fact]
    public void PicksOneOfTwoLegendaryKeepsBySeededRank()
    {
        ImmutableArray<PlaytestActionView> keeps =
        [
            .. Enumerable.Range(0, 2).Select(static index => Action(
                $"keep_legendary_permanent:p2:battlefield:{index}",
                "keep_legendary_permanent",
                args: RulesValue.Map([("object_id", $"p2:battlefield:{index}")]))),
        ];
        var expected = keeps.MinBy(action => SeededRank.Compute(Seed, "p2", action.Id), StringComparer.Ordinal)!.Id;

        var decision = Choose(keeps);

        Assert.Equal(expected, decision.ActionId);
        Assert.Equal(-1L, decision.Score);
        Assert.Equal("unknown_action_type", decision.Reason);
        Assert.Empty(decision.InputArgs.Entries);
        Assert.Equal(expected, Choose([.. keeps.Reverse()]).ActionId);
    }

    [Fact]
    public void BottomsTheOwedCountFromTheSeatsOwnHandInRankOrder()
    {
        var session = Session;
        var state = PlaytestDriver.Start(session, PlaytestGameFixtures.Table(Seed));
        state = session.ApplyHumanAction(state, "mulligan", RulesValue.EmptyMap).Value!;
        state = session.AdvanceAi(state, PlaytestStopReasons.StepBudget).State;
        state = session.ApplyHumanAction(state, "mulligan", RulesValue.EmptyMap).Value!;
        state = session.AdvanceAi(state, PlaytestStopReasons.StepBudget).State;
        var bottom = PlaytestDriver.HumanAction(session, state, "bottom_hand")!;
        var context = PlaytestDriver.HumanContext(session, state, bottom);
        var hand = context.Table.Players["p1"].Zones.Hand!.Value;

        var decision = Policy.Choose(context).Value!;

        Assert.Equal(990L, decision.Score);
        Assert.Equal("bottom_opening_hand", decision.Reason);
        var expected = hand.Select(static card => card.Id).OrderBy(id => SeededRank.Compute(Seed, "p1", id), StringComparer.Ordinal).First();
        Assert.Equal(RulesValue.Map([("object_ids", RulesValue.List([expected]))]), decision.InputArgs);
        Assert.True(session.ApplyHumanAction(state, decision.ActionId, decision.InputArgs).IsSuccess);
    }

    [Fact]
    public void BottomHandReadsTheHandNotTheOptions()
    {
        var context = Context(Action(
            "bottom_hand",
            "bottom_hand",
            args: RulesValue.Map([("required_count", 2L)]),
            inputs: Input("object_ids", "object_ids", true, Option("p3:library:0", "p3:library:0"))));
        var hand = context.Table.Players["p2"].Zones.Hand!.Value;

        var decision = Policy.Choose(context).Value!;

        var expected = hand.Select(static card => card.Id).OrderBy(id => SeededRank.Compute(Seed, "p2", id), StringComparer.Ordinal).Take(2);
        Assert.Equal(RulesValue.Map([("object_ids", RulesValue.List(expected.Select(static id => (RulesValue)id)))]), decision.InputArgs);
    }

    [Fact]
    public void RevealsTheLowestOrdinalOptionForARevealLand()
    {
        var session = Session;
        var (state, play) = PlaytestDriver.HumanLandPlay(session, Seed, "vineglimmer-snarl", "forest");
        var reveal = Assert.Single(play.Inputs);
        Assert.Equal("reveal_card_id", reveal.Key);
        Assert.False(reveal.Required);

        var decision = Policy.Choose(PlaytestDriver.HumanContext(session, state, play)).Value!;

        var lowest = reveal.Options.OrderBy(static option => option.Id, StringComparer.Ordinal).First();
        Assert.Equal(RulesValue.Map([("reveal_card_id", lowest.Value)]), decision.InputArgs);
        var applied = session.ApplyHumanAction(state, decision.ActionId, decision.InputArgs).Value!;
        Assert.False(PlaytestDriver.Battlefield(session, applied, "Vineglimmer Snarl").Tapped);
    }

    [Fact]
    public void LeavesOutTheOptionalLifePaymentOfAShockLand()
    {
        var session = Session;
        var (state, play) = PlaytestDriver.HumanLandPlay(session, Seed, "breeding-pool", "island");
        Assert.Contains(play.Inputs, static input => input.Key == "pay_life" && !input.Required);

        var decision = Policy.Choose(PlaytestDriver.HumanContext(session, state, play)).Value!;

        Assert.Equal("play_available_land", decision.Reason);
        Assert.Empty(decision.InputArgs.Entries);
        var applied = session.ApplyHumanAction(state, decision.ActionId, decision.InputArgs).Value!;
        Assert.True(PlaytestDriver.Battlefield(session, applied, "Breeding Pool").Tapped);
        Assert.Equal(40, session.View(applied).Table.Players["p1"].Life);
    }

    [Fact]
    public void ChoosesAManaColorByRankFromThePublishedColors()
    {
        var session = Session;
        var (state, play) = PlaytestDriver.HumanLandPlay(session, Seed, "command-tower", "forest");
        state = session.ApplyHumanAction(state, play.Id, RulesValue.EmptyMap).Value!;
        var tap = PlaytestDriver.HumanAction(session, state, "activate_mana_ability", "Command Tower")!;
        var color = Assert.Single(tap.Inputs);

        var decision = Policy.Choose(PlaytestDriver.HumanContext(session, state, tap)).Value!;

        var expected = color.Options.OrderBy(option => SeededRank.Compute(Seed, "p1", option.Id), StringComparer.Ordinal).First();
        Assert.Equal(700L, decision.Score);
        Assert.Equal(RulesValue.Map([("color", expected.Value)]), decision.InputArgs);
        Assert.True(session.ApplyHumanAction(state, decision.ActionId, decision.InputArgs).IsSuccess);
    }

    [Fact]
    public void PassesAScryTriggerWithoutAChoiceSoTheCardStaysOnTop()
    {
        var session = Session;
        var (state, play) = PlaytestDriver.HumanLandPlay(session, Seed, "temple-of-enlightenment", "island");
        state = session.ApplyHumanAction(state, play.Id, RulesValue.EmptyMap).Value!;
        var pass = PlaytestDriver.HumanAction(session, state, "pass_priority")!;
        Assert.Contains(pass.Inputs, static input => input.Key == "scry_bottom" && !input.Required);

        var decision = Policy.Choose(PlaytestDriver.HumanContext(session, state, pass)).Value!;

        Assert.Equal("pass_no_useful_action", decision.Reason);
        Assert.Empty(decision.InputArgs.Entries);
        Assert.True(session.ApplyHumanAction(state, decision.ActionId, decision.InputArgs).IsSuccess);
    }

    [Fact]
    public void TargetsTheFirstPublishedOpponentWhenNoGraveyardHasCards()
    {
        var session = Session;
        var (state, play) = PlaytestDriver.HumanLandPlay(session, Seed, "bojuka-bog", "swamp");
        state = session.ApplyHumanAction(state, play.Id, RulesValue.EmptyMap).Value!;
        var pass = PlaytestDriver.HumanAction(session, state, "pass_priority")!;
        var target = Assert.Single(pass.Inputs);
        Assert.Equal("p1", target.Options[0].Id);

        var decision = Policy.Choose(PlaytestDriver.HumanContext(session, state, pass)).Value!;

        Assert.Equal(0L, decision.Score);
        Assert.Equal("pass_with_target_player", decision.Reason);
        Assert.Equal(RulesValue.Map([("target_player_id", "p2")]), decision.InputArgs);
        Assert.True(session.ApplyHumanAction(state, decision.ActionId, decision.InputArgs).IsSuccess);
    }

    [Fact]
    public void TargetsTheFullestOpponentGraveyardAndBreaksTiesByRank()
    {
        var decision = Choose(Action("pass_priority", "pass_priority", inputs: Input(
            "target_player_id",
            "player",
            true,
            Graveyard("p1", 1),
            Graveyard("p2", 9),
            Graveyard("p3", 4),
            Graveyard("p4", 4))));

        var expected = MinRank("p3", "p4");
        Assert.Equal(RulesValue.Map([("target_player_id", expected)]), decision.InputArgs);
    }

    [Fact]
    public void TargetsItselfOnlyWhenItIsTheOnlyOption()
    {
        var decision = Choose(Action("pass_priority", "pass_priority", inputs: Input("target_player_id", "player", true, Graveyard("p2", 0))));

        Assert.Equal(RulesValue.Map([("target_player_id", "p2")]), decision.InputArgs);
    }

    [Fact]
    public void TargetsATappedObjectFirstThenByRank()
    {
        ImmutableArray<ActionInputOption> options =
        [
            Tapped("p3:battlefield:0", false),
            Tapped("p3:battlefield:1", true),
            Tapped("p4:battlefield:0", true),
            Tapped("p4:battlefield:1", false),
        ];
        var decision = Choose(Action("activate:p2:key:0", "activate_ability", inputs: Input("target_object_id", "object", true, options)));

        var expected = MinRank("p3:battlefield:1", "p4:battlefield:0");
        Assert.Equal(550L, decision.Score);
        Assert.Equal("activate_targeted_ability", decision.Reason);
        Assert.Equal(RulesValue.Map([("target_object_id", expected)]), decision.InputArgs);

        var untapped = Choose(Action("activate:p2:key:0", "activate_ability", inputs: Input("target_object_id", "object", true, options[0], options[3])));
        var byRank = MinRank("p3:battlefield:0", "p4:battlefield:1");
        Assert.Equal(RulesValue.Map([("target_object_id", byRank)]), untapped.InputArgs);
    }

    [Fact]
    public void CastsAnXSpellForTheLargestPublishedX()
    {
        var decision = Choose(Action("cast:p2:library:7", "cast_spell", inputs: Input(
            "x_value",
            "integer",
            true,
            Option("0", 0L),
            Option("3", 3L),
            Option("1", 1L),
            Option("neg", -4L))));

        Assert.Equal(600L, decision.Score);
        Assert.Equal(RulesValue.Map([("x_value", 3L)]), decision.InputArgs);
    }

    [Theory]
    [InlineData("activate_ability", "library_card_id")]
    [InlineData("activate_mana_ability", "target_object_id")]
    [InlineData("cast_spell", "target_object_id")]
    public void ScoresUnsupportedRequiredInputsBelowEverything(string type, string key)
    {
        var unsupported = Action(type + ":p2:0", type, inputs: Input(key, "object", true, Option("p3:battlefield:0", "p3:battlefield:0")));

        var alone = Choose(unsupported);
        Assert.Equal(-2L, alone.Score);
        Assert.Equal("unsupported_required_input", alone.Reason);
        Assert.Empty(alone.InputArgs.Entries);

        Assert.Equal("assign_combat_damage", Choose(unsupported, Action("assign_combat_damage", "assign_combat_damage")).ActionId);
    }

    [Fact]
    public void ScoresALibrarySearchAsUnsupportedEvenWhenItsCardChoiceIsOptional()
    {
        var session = Session;
        var (state, play) = PlaytestDriver.HumanLandPlay(session, Seed, "terramorphic-expanse", "forest");
        state = session.ApplyHumanAction(state, play.Id, RulesValue.EmptyMap).Value!;
        var search = PlaytestDriver.HumanAction(session, state, "activate_ability", "Terramorphic Expanse")!;
        Assert.Contains(search.Inputs, static input => input.Key == "library_card_id" && !input.Required);
        var pass = PlaytestDriver.HumanAction(session, state, "pass_priority")!;

        var alone = Policy.Choose(PlaytestDriver.HumanContext(session, state, search)).Value!;
        Assert.Equal(-2L, alone.Score);
        Assert.Equal("unsupported_required_input", alone.Reason);
        Assert.Empty(alone.InputArgs.Entries);
        Assert.Equal("pass_priority", Policy.Choose(PlaytestDriver.HumanContext(session, state, search, pass)).Value!.ActionId);

        var lore = Choose(Action("cast:p2:library:5", "cast_spell", inputs: Input("library_card_id", "library_card", false, Option("p2:library:9", "p2:library:9"))));
        Assert.Equal(-2L, lore.Score);
        Assert.Equal("unsupported_required_input", lore.Reason);
    }

    [Fact]
    public void PassesEvenWhenTheStackAsksForALibraryCard()
    {
        var decision = Choose(Action("pass_priority", "pass_priority", inputs: Input("library_card_id", "library_card", false, Option("p2:library:9", "p2:library:9"))));

        Assert.Equal(0L, decision.Score);
        Assert.Equal("pass_no_useful_action", decision.Reason);
        Assert.Empty(decision.InputArgs.Entries);
    }

    [Fact]
    public void FailsWithoutActionsOrSeed()
    {
        var context = Context(Action("pass_priority", "pass_priority"));

        Assert.Equal("illegal_action_id", Policy.Choose(context with { LegalActions = [] }).Error!.Code);
        Assert.Equal("illegal_action_id", Policy.Choose(context with { LegalActions = default }).Error!.Code);
        Assert.Equal("invalid_seed", Policy.Choose(context with { Seed = string.Empty }).Error!.Code);
    }

    [Fact]
    public void ChoosesOnlyActionsTheContextPublishes()
    {
        var session = Session;
        var state = PlaytestDriver.Start(session, PlaytestGameFixtures.Table(Seed));
        state = session.ApplyHumanAction(state, "keep_hand", RulesValue.EmptyMap).Value!;
        var context = session.AiDecisionContext(state, "p2")!;

        var decision = Policy.Choose(context).Value!;

        Assert.Contains(context.LegalActions, action => action.Id == decision.ActionId);
        Assert.Equal("keep_hand", decision.ActionId);
        Assert.Equal("keep_opening_hand", decision.Reason);
    }

    [Fact]
    public void AcceptsNoGameState()
    {
        var parameters = typeof(OpponentPolicy)
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
            .SelectMany(static method => method.GetParameters())
            .Select(static parameter => parameter.ParameterType);

        Assert.DoesNotContain(typeof(GameState), parameters);
        Assert.Equal(
            [typeof(PlaytestAiDecisionContext)],
            typeof(IPlaytestOpponentPolicy).GetMethods().Single().GetParameters().Select(static parameter => parameter.ParameterType));
    }

    private PlaytestAiDecision Choose(params ImmutableArray<PlaytestActionView> actions)
    {
        var decided = Policy.Choose(Context(actions));
        Assert.True(decided.IsSuccess, decided.Error?.Code);
        return decided.Value;
    }

    /// <summary><c>p2</c>'s real opening context with its actions replaced.</summary>
    private PlaytestAiDecisionContext Context(params ImmutableArray<PlaytestActionView> actions)
    {
        var state = PlaytestDriver.Start(Session, PlaytestGameFixtures.Table(Seed));
        return Session.AiDecisionContext(state, "p2")! with { LegalActions = actions };
    }

    /// <summary>The identifier <c>p2</c> ranks lowest under the test seed.</summary>
    private static string MinRank(params ReadOnlySpan<string> ids)
    {
        var best = ids[0];
        foreach (var id in ids)
        {
            if (string.CompareOrdinal(SeededRank.Compute(Seed, "p2", id), SeededRank.Compute(Seed, "p2", best)) < 0)
            {
                best = id;
            }
        }

        return best;
    }

    private static ActionInputOption Graveyard(string playerId, long count) =>
        Option(playerId, playerId, RulesValue.Map([("graveyard_count", count)]));

    private static ActionInputOption Tapped(string objectId, bool tapped) =>
        Option(objectId, objectId, RulesValue.Map([("tapped", tapped)]));
}
