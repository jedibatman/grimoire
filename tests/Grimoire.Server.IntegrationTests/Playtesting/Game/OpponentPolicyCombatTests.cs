using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.Server.Features.Playtesting.Internal.Game;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Playtesting.Game.PolicyShapes;

namespace Grimoire.Server.IntegrationTests.Playtesting.Game;

/// <summary>
/// The opponent policy's command-zone choice, attacks, and blocks. Each context is <c>p2</c>'s
/// real opening context with a hand-built table and declaration, so only the combat facts vary.
/// </summary>
public sealed class OpponentPolicyCombatTests : IDisposable
{
    private const string Seed = "policy-seed";

    private static readonly ImmutableArray<string> Defenders = ["p1", "p3", "p4"];

    private static readonly string[] TiedDefenders = ["p1", "p3"];

    private readonly ServiceProvider services = PlaytestGameFixtures.NewServices();

    private IPlaytestSession Session => services.GetRequiredService<IPlaytestSession>();

    private IPlaytestOpponentPolicy Policy => services.GetRequiredService<IPlaytestOpponentPolicy>();

    public void Dispose() => services.Dispose();

    [Fact]
    public void ReturnsADeadCommanderToTheCommandZone()
    {
        var leave = Action("choose_commander_zone:p2:battlefield:0:graveyard", "choose_commander_zone", args: Destination("graveyard"));
        var back = Action("choose_commander_zone:p2:battlefield:0:command", "choose_commander_zone", args: Destination("command"));

        var decision = Decide(Opening(), leave, back);

        Assert.Equal((back.Id, 995L, "return_commander_to_command_zone"), (decision.ActionId, decision.Score, decision.Reason));
        Assert.Empty(decision.InputArgs.Entries);
        var alone = Decide(Opening(), leave);
        Assert.Equal((985L, "leave_commander_in_graveyard"), (alone.Score, alone.Reason));
    }

    [Fact]
    public void AssignsCombatDamageByName()
    {
        var decision = Decide(Opening(), Action("assign_combat_damage", "assign_combat_damage"));

        Assert.Equal((450L, "assign_combat_damage"), (decision.Score, decision.Reason));
    }

    [Fact]
    public void AttacksTheLowestLifeDefenderWithEveryCreatureNoBlockerPunishes()
    {
        // p3 has the lowest life; its 2/3 kills the 2/2 and survives, but not the 3/3.
        PermanentView[] battlefield =
        [
            Creature("p2:battlefield:0", "p2", 3, 3),
            Creature("p2:battlefield:1", "p2", 2, 2),
            Creature("p2:battlefield:2", "p2", 0, 4),
            Creature("p3:battlefield:0", "p3", 2, 3),
            Creature("p1:battlefield:0", "p1", 9, 9),
        ];
        var table = Table(Opening(), Life(("p1", 40), ("p3", 20), ("p4", 30)), battlefield);

        var decision = Decide(table, Attacks("p2:battlefield:0", "p2:battlefield:1", "p2:battlefield:2"));

        Assert.Equal((450L, "declare_attacks"), (decision.Score, decision.Reason));
        Assert.Equal(Attackers(("p2:battlefield:0", "p3")), decision.InputArgs);
    }

    [Fact]
    public void BreaksALifeTieBetweenDefendersByRank()
    {
        var table = Table(Opening(), Life(("p1", 20), ("p3", 20), ("p4", 30)), [Creature("p2:battlefield:0", "p2", 3, 3)]);
        var defender = TiedDefenders.MinBy(id => SeededRank.Compute(Seed, "p2", id), StringComparer.Ordinal)!;

        var decision = Decide(table, Attacks("p2:battlefield:0"));

        Assert.Equal(Attackers(("p2:battlefield:0", defender)), decision.InputArgs);
    }

    [Theory]
    [InlineData("tapped blocker", true)]
    [InlineData("damaged blocker", true)]
    [InlineData("flying attacker over a ground blocker", true)]
    [InlineData("indestructible attacker", true)]
    [InlineData("flying attacker into reach", false)]
    [InlineData("untouched blocker", false)]
    public void AttacksOnlyWhenNoUntappedBlockerKillsAndSurvives(string position, bool attacks)
    {
        var attacker = position switch
        {
            "flying attacker over a ground blocker" or "flying attacker into reach" => Creature("p2:battlefield:0", "p2", 2, 2, keywords: ["flying"]),
            "indestructible attacker" => Creature("p2:battlefield:0", "p2", 2, 2, indestructible: true),
            _ => Creature("p2:battlefield:0", "p2", 2, 2),
        };
        var blocker = position switch
        {
            "tapped blocker" => Creature("p3:battlefield:0", "p3", 3, 4, tapped: true),
            "damaged blocker" => Creature("p3:battlefield:0", "p3", 3, 4, damage: 2),
            "flying attacker into reach" => Creature("p3:battlefield:0", "p3", 3, 4, keywords: ["reach"]),
            _ => Creature("p3:battlefield:0", "p3", 3, 4),
        };
        var table = Table(Opening(), Life(("p1", 40), ("p3", 10), ("p4", 40)), [attacker, blocker]);

        var decision = Decide(table, Attacks("p2:battlefield:0"));

        Assert.Equal(attacks ? Attackers(("p2:battlefield:0", "p3")) : Attackers(), decision.InputArgs);
        Assert.Equal(attacks ? "declare_attacks" : "decline_attacks", decision.Reason);
    }

    [Fact]
    public void DeclinesAnAttackWithNoRows()
    {
        var decision = Decide(Opening(), Action("declare_attackers", "declare_attackers", inputs: [Input("attackers", "attackers", false)]));

        Assert.Equal((450L, "decline_attacks"), (decision.Score, decision.Reason));
        Assert.Equal(Attackers(), decision.InputArgs);
    }

    [Fact]
    public void BlocksWithTheCheapestBlockerThatKillsAndSurvives()
    {
        PermanentView[] battlefield =
        [
            Creature("p1:battlefield:0", "p1", 3, 3),
            Creature("p2:battlefield:0", "p2", 5, 5),
            Creature("p2:battlefield:1", "p2", 3, 4),
            Creature("p2:battlefield:2", "p2", 1, 1),
        ];
        var table = Table(Opening(), Life(("p2", 40)), battlefield, [("p1:battlefield:0", "p2")]);

        var decision = Decide(table, Blocks(["p2:battlefield:0", "p2:battlefield:1", "p2:battlefield:2"], ["p1:battlefield:0"]));

        Assert.Equal((450L, "declare_blocks"), (decision.Score, decision.Reason));
        Assert.Equal(Blockers(("p2:battlefield:1", "p1:battlefield:0")), decision.InputArgs);
    }

    [Fact]
    public void BlocksSafelyWhenNoBlockerCanKill()
    {
        PermanentView[] battlefield =
        [
            Creature("p1:battlefield:0", "p1", 4, 4),
            Creature("p2:battlefield:0", "p2", 1, 1),
            Creature("p2:battlefield:1", "p2", 1, 5),
        ];
        var table = Table(Opening(), Life(("p2", 40)), battlefield, [("p1:battlefield:0", "p2")]);

        var decision = Decide(table, Blocks(["p2:battlefield:0", "p2:battlefield:1"], ["p1:battlefield:0"]));

        Assert.Equal(Blockers(("p2:battlefield:1", "p1:battlefield:0")), decision.InputArgs);
    }

    [Theory]
    [InlineData(8L, true)]
    [InlineData(9L, true)]
    [InlineData(10L, false)]
    public void ChumpBlocksOnlyToSurviveLethalDamage(long life, bool chumps)
    {
        PermanentView[] battlefield =
        [
            Creature("p1:battlefield:0", "p1", 5, 5),
            Creature("p3:battlefield:0", "p3", 4, 4),
            Creature("p2:battlefield:0", "p2", 1, 1),
            Creature("p2:battlefield:1", "p2", 2, 2),
        ];
        var table = Table(Opening(), Life(("p2", life)), battlefield, [("p1:battlefield:0", "p2"), ("p3:battlefield:0", "p2")]);

        var decision = Decide(table, Blocks(["p2:battlefield:0", "p2:battlefield:1"], ["p1:battlefield:0", "p3:battlefield:0"]));

        // The biggest attacker takes the cheapest chump; 4 damage then gets through.
        Assert.Equal(chumps ? Blockers(("p2:battlefield:0", "p1:battlefield:0")) : Blockers(), decision.InputArgs);
        Assert.Equal(chumps ? "declare_blocks" : "decline_blocks", decision.Reason);
    }

    [Fact]
    public void ChumpBlocksALethalCommanderBeforeABiggerAttacker()
    {
        PermanentView[] battlefield =
        [
            Creature("p1:battlefield:0", "p1", 3, 3, commanderDesignationId: "p1:commander:0"),
            Creature("p3:battlefield:0", "p3", 6, 6),
            Creature("p2:battlefield:0", "p2", 1, 1),
        ];
        var table = Table(
            Opening(),
            Life(("p2", 40)),
            battlefield,
            [("p1:battlefield:0", "p2"), ("p3:battlefield:0", "p2")],
            [("p2", "p1:commander:0", 18)]);

        var decision = Decide(table, Blocks(["p2:battlefield:0"], ["p1:battlefield:0", "p3:battlefield:0"]));

        Assert.Equal(Blockers(("p2:battlefield:0", "p1:battlefield:0")), decision.InputArgs);

        // Below the threshold, nothing threatens the seat, so it keeps its 1/1 home.
        var safe = Table(Opening(), Life(("p2", 40)), battlefield, [("p1:battlefield:0", "p2"), ("p3:battlefield:0", "p2")], [("p2", "p1:commander:0", 17)]);
        Assert.Equal(Blockers(), Decide(safe, Blocks(["p2:battlefield:0"], ["p1:battlefield:0", "p3:battlefield:0"])).InputArgs);
    }

    [Fact]
    public void SkipsAnAttackerNoBlockerCanReachAndChumpsTheNext()
    {
        PermanentView[] battlefield =
        [
            Creature("p1:battlefield:0", "p1", 6, 6, keywords: ["flying"]),
            Creature("p3:battlefield:0", "p3", 4, 4),
            Creature("p2:battlefield:0", "p2", 1, 1),
        ];
        var table = Table(Opening(), Life(("p2", 9)), battlefield, [("p1:battlefield:0", "p2"), ("p3:battlefield:0", "p2")]);

        // The engine publishes no row for the flier, so only the ground attacker can be blocked.
        var decision = Decide(table, Blocks(["p2:battlefield:0"], ["p3:battlefield:0"]));

        Assert.Equal(Blockers(("p2:battlefield:0", "p3:battlefield:0")), decision.InputArgs);
    }

    [Fact]
    public void UsesEachBlockerOnce()
    {
        PermanentView[] battlefield =
        [
            Creature("p1:battlefield:0", "p1", 2, 2),
            Creature("p3:battlefield:0", "p3", 2, 2),
            Creature("p2:battlefield:0", "p2", 3, 3),
        ];
        var table = Table(Opening(), Life(("p2", 40)), battlefield, [("p1:battlefield:0", "p2"), ("p3:battlefield:0", "p2")]);

        var decision = Decide(table, Blocks(["p2:battlefield:0"], ["p1:battlefield:0", "p3:battlefield:0"]));

        var blocks = Assert.IsType<RulesList>(decision.InputArgs.Entries["blockers"]);
        Assert.Single(blocks.Items);
    }

    private static RulesMap Destination(string destination) => RulesValue.Map([("destination", destination), ("object_id", "p2:battlefield:0")]);

    private static Dictionary<string, long> Life(params (string PlayerId, long Life)[] totals) =>
        totals.ToDictionary(static total => total.PlayerId, static total => total.Life, StringComparer.Ordinal);

    /// <summary>A declaration offering each attacker against each defender, by attacker then defender.</summary>
    private static PlaytestActionView Attacks(params string[] attackerIds) => Action(
        "declare_attackers",
        "declare_attackers",
        inputs:
        [
            Input(
                "attackers",
                "attackers",
                false,
                [.. attackerIds.SelectMany(attacker => Defenders.Select(defender => Option(
                    $"{attacker}:attacks:{defender}",
                    RulesValue.Map([("attacker_id", attacker), ("defending_player_id", defender)]))))]),
        ]);

    /// <summary>A declaration offering each blocker against each attacker, by blocker then attacker.</summary>
    private static PlaytestActionView Blocks(string[] blockerIds, string[] attackerIds) => Action(
        "declare_blockers",
        "declare_blockers",
        inputs:
        [
            Input(
                "blockers",
                "blockers",
                false,
                [.. blockerIds.SelectMany(blocker => attackerIds.Select(attacker => Option(
                    $"{blocker}:blocks:{attacker}",
                    RulesValue.Map([("blocker_id", blocker), ("attacker_id", attacker)]))))]),
        ]);

    private static RulesMap Attackers(params (string Attacker, string Defender)[] rows) => RulesValue.Map(
    [
        ("attackers", RulesValue.List(rows.Select(static row => (RulesValue)RulesValue.Map([("attacker_id", row.Attacker), ("defending_player_id", row.Defender)])))),
    ]);

    private static RulesMap Blockers(params (string Blocker, string Attacker)[] rows) => RulesValue.Map(
    [
        ("blockers", RulesValue.List(rows.Select(static row => (RulesValue)RulesValue.Map([("blocker_id", row.Blocker), ("attacker_id", row.Attacker)])))),
    ]);

    /// <summary><c>p2</c>'s real opening table.</summary>
    private GameView Opening() => Session.AiDecisionContext(PlaytestDriver.Start(Session, PlaytestGameFixtures.Table(Seed)), "p2")!.Table;

    private PlaytestAiDecision Decide(GameView table, params ImmutableArray<PlaytestActionView> actions)
    {
        var context = Session.AiDecisionContext(PlaytestDriver.Start(Session, PlaytestGameFixtures.Table(Seed)), "p2")! with
        {
            Table = table,
            LegalActions = actions,
        };
        var decided = Policy.Choose(context);
        Assert.True(decided.IsSuccess, decided.Error?.Code);
        return decided.Value;
    }
}
