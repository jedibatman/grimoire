using System.Collections.Immutable;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Engine.Mana;
using Grimoire.GameRules.Tests.Engine.Resolution;
using Grimoire.GameRules.Tests.Engine.Turn;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Compilation.Verified;

/// <summary>
/// Shared behavior checks for the Verified cases (design Decision 7). Each drives a walk card's
/// compiled capability through the generated scenario and published actions, and asserts what the
/// case expects of the card (life totals, zones, mana, tapped state), never its tree or records.
/// </summary>
internal static class VerifiedBehavior
{
    private const string Controller = "p1";

    /// <summary>The compiled capability of the walk-fixture card with this name.</summary>
    public static CardCapability Walk(string name)
    {
        var card = OracleCompiler.Compile(WalkFixtureFacts.Cards.Single(card => card.Name == name));
        Assert.Equal(CompilationOutcome.Complete, card.Outcome);
        return card.Capability!;
    }

    /// <summary>Runs the card's generated scenario, which must pass.</summary>
    public static GeneratedScenario.Run Passed(CardCapability card, Func<GameState, GameState>? arrange = null)
    {
        var run = GeneratedScenario.RunOnce(card, arrange);
        Assert.True(run.Result == GeneratedScenarioResult.Passed, card.Name + ": " + run.Result + " " + run.Detail);
        return run;
    }

    /// <summary>The card's object on seat 1's battlefield after its scenario.</summary>
    public static GameObject Permanent(GameState game, CardCapability card) =>
        Assert.Single(game.Players[Controller].Zones.Battlefield, permanent => permanent.CardId == card.OracleCardId);

    /// <summary>
    /// A land is played, enters tapped or not, and, untapped, its first mana ability adds one of each
    /// expected mana, one published option at a time. <paramref name="arrange"/> sets up the state
    /// before the ability is activated, such as a commander for a commander-identity choice.
    /// </summary>
    public static void TapsFor(CardCapability card, bool entersTapped, ImmutableArray<string> produces, Func<GameState, GameState>? arrange = null)
    {
        var run = Passed(card);
        var permanent = Permanent(run.Final!, card);
        Assert.Equal(entersTapped, permanent.Tapped);
        Assert.Equal(produces, Produced(run.Final!, permanent.Id, arrange));
    }

    /// <summary>The mana each published option of the permanent's first mana ability adds, as color codes, after readying it.</summary>
    public static ImmutableArray<string> Produced(GameState game, string objectId, Func<GameState, GameState>? arrange = null)
    {
        var ready = TurnTestGames.EditZone(game, Controller, Zone.Battlefield, permanent => permanent.Id == objectId ? permanent with { Tapped = false, SummoningSick = false } : permanent);
        ready = (arrange ?? (static state => state))(ready with { ManaPools = ready.ManaPools.SetItem(Controller, new ManaPool()) });
        var actionId = "activate_mana:" + objectId + ":0";
        var action = Assert.Single(RulesEngine.LegalActions(ready, Controller, Viewer.Seat(Controller)), action => action.Id == actionId);
        var choice = action.Inputs.FirstOrDefault(static input => !input.Options.IsEmpty);
        ImmutableArray<ImmutableArray<KeyValuePair<string, global::Grimoire.GameRules.Canonical.RulesValue>>> answers = choice is null
            ? [[]]
            : [.. choice.Options.Select(option => ImmutableArray.Create(KeyValuePair.Create(choice.Key, option.Value)))];
        return
        [
            .. answers.Select(answer =>
            {
                var applied = RulesEngine.ApplyLegalAction(ready, Controller, Viewer.Seat(Controller), actionId, ready.StateHash, answer);
                Assert.True(applied.IsSuccess, actionId);
                return Codes(applied.Value.ManaPoolOf(Controller));
            }),
        ];
    }

    /// <summary>A creature spell resolves onto the battlefield with its power, toughness, and keywords.</summary>
    public static GameState Creature(CardCapability card, long power, long toughness, params ImmutableArray<string> keywords)
    {
        var final = Passed(card).Final!;
        var creature = Permanent(final, card);
        Assert.Equal((power, toughness), (final.CurrentPower(creature), final.CurrentToughness(creature)));
        Assert.Equal(keywords, final.CurrentKeywords(creature));
        return final;
    }

    /// <summary>A shock land enters untapped when its controller pays 2 life, and tapped otherwise.</summary>
    public static void PaysLifeOrEntersTapped(CardCapability card, ImmutableArray<string> produces)
    {
        TapsFor(card, entersTapped: true, produces);
        var (entered, life) = PlayedAgain(card, null, "pay_life");
        Assert.False(entered.Tapped);
        Assert.Equal(38, life);
    }

    /// <summary>A snarl enters untapped when its controller reveals a land of one of its types, and tapped otherwise.</summary>
    public static void RevealsOrEntersTapped(CardCapability card, string revealed, ImmutableArray<string> produces)
    {
        TapsFor(card, entersTapped: true, produces);
        var (entered, life) = PlayedAgain(card, revealed, "reveal_card_id");
        Assert.False(entered.Tapped);
        Assert.Equal(40, life);
    }

    /// <summary>The scenario's applied effects of a kind.</summary>
    public static ImmutableArray<GameEvent> Applied(GameState game, string effect) => ResolutionTestGames.Applied(game, effect);

    /// <summary>
    /// Activates the permanent's activated ability <paramref name="index"/> from the battlefield with
    /// the pool given, answering every input with its first option, and resolves the stack.
    /// </summary>
    public static GameState ActivateAndResolve(GameState game, string objectId, int index, ManaPool pool)
    {
        var ready = TurnTestGames.EditZone(game, Controller, Zone.Battlefield, permanent => permanent.Id == objectId ? permanent with { Tapped = false, SummoningSick = false } : permanent);
        ready = ready with { ManaPools = ready.ManaPools.SetItem(Controller, pool) };
        return Resolve(AssertSuccess(GeneratedScenario.ApplyPublished(ready, Controller, "activate:" + objectId + ":" + index.ToString(System.Globalization.CultureInfo.InvariantCulture), true)));
    }

    /// <summary>Passes priority until the stack is empty.</summary>
    public static GameState Resolve(GameState game)
    {
        for (var step = 0; !game.Stack.IsEmpty; step++)
        {
            Assert.True(step < GeneratedScenario.StepLimit, "the stack did not resolve");
            game = AssertSuccess(GeneratedScenario.ApplyPublished(game, game.PriorityPlayerId!, "pass_priority"));
        }

        return game;
    }

    public static GameState AssertSuccess(RulesResult<GameState> result)
    {
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Code);
        return result.Value;
    }

    /// <summary>
    /// Plays a second copy of the land from hand as a fresh land play, with <paramref name="revealed"/>
    /// also in hand when given, answering the named input with its last option; returns the entered
    /// land and the controller's life.
    /// </summary>
    private static (GameObject Entered, long Life) PlayedAgain(CardCapability card, string? revealed, string input)
    {
        var (game, ids) = GeneratedScenario.Add(Passed(card).Final!, Controller, Zone.Hand, [card.OracleCardId]);
        if (revealed is not null)
        {
            game = GeneratedScenario.Add(game, Controller, Zone.Hand, [revealed]).Game;
        }

        game = game with { LandPlays = game.LandPlays.Remove(Controller) };
        var playId = "play_land:" + ids[0];
        var action = Assert.Single(RulesEngine.LegalActions(game, Controller, Viewer.Seat(Controller)), action => action.Id == playId);
        var answer = Assert.Single(action.Inputs, candidate => candidate.Key == input);
        var played = AssertSuccess(RulesEngine.ApplyLegalAction(game, Controller, Viewer.Seat(Controller), playId, game.StateHash, [KeyValuePair.Create(input, answer.Options[^1].Value)]));
        var entered = Assert.Single(played.Players[Controller].Zones.Battlefield, permanent => !game.Players[Controller].Zones.Battlefield.Any(existing => existing.Id == permanent.Id));
        Assert.Equal(card.OracleCardId, entered.CardId);
        return (entered, played.Players[Controller].Life);
    }

    private static string Codes(ManaPool pool) =>
        new string('W', (int)pool.White) + new string('U', (int)pool.Blue) + new string('B', (int)pool.Black) +
        new string('R', (int)pool.Red) + new string('G', (int)pool.Green) + new string('C', (int)pool.Colorless);
}
