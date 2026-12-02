using System.Collections.Immutable;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Engine.Mana;
using Grimoire.GameRules.Tests.Engine.Turn;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Compilation.Verified.VerifiedBehavior;

namespace Grimoire.GameRules.Tests.Compilation.Verified;

/// <summary>The behavior of each walk-fixture card's Verified case, by card (design Decision 7).</summary>
internal static class VerifiedCases
{
    private const string Vanilla = "generated-scenario-vanilla";

    public static void BasicLand(string name, string color) => TapsFor(Walk(name), entersTapped: false, [color]);

    public static void ShockLand(string name, string first, string second) => PaysLifeOrEntersTapped(Walk(name), [first, second]);

    public static void Snarl(string name, string revealed, string first, string second) => RevealsOrEntersTapped(Walk(name), revealed, [first, second]);

    /// <summary>A Temple enters tapped, scries 1 as it enters, and taps for either of its colors.</summary>
    public static void Temple(string name, string first, string second)
    {
        var card = Walk(name);
        TapsFor(card, entersTapped: true, [first, second]);
        Assert.Single(Applied(Passed(card).Final!, "scry"));
    }

    /// <summary>Bojuka Bog enters tapped, exiles one player's graveyard as it enters, and taps for black.</summary>
    public static void BojukaBog()
    {
        var card = Walk("Bojuka Bog");
        TapsFor(card, entersTapped: true, ["B"]);
        var final = Passed(card).Final!;
        Assert.Equal(1, final.Players.Values.Count(static player => player.Zones.Graveyard.IsEmpty));
        Assert.Equal(1, final.Players.Values.Sum(static player => player.Zones.Exile.Length));
    }

    /// <summary>Terramorphic Expanse taps and sacrifices itself to put a basic land from the library onto the battlefield tapped.</summary>
    public static void TerramorphicExpanse()
    {
        var card = Walk("Terramorphic Expanse");
        var final = Passed(card).Final!;
        var game = ManaTestGames.Place(final, final.SnapshotBundle, "p1", Zone.Library, TestCards.Card("generated-scenario-basic-g"));
        var resolved = ActivateAndResolve(game, Permanent(game, card).Id, 0, new ManaPool());

        Assert.Contains(resolved.Players["p1"].Zones.Graveyard, permanent => permanent.CardId == card.OracleCardId);
        Assert.Single(resolved.Players["p1"].Zones.Battlefield, static permanent => permanent.CardId == "generated-scenario-basic-g" && permanent.Tapped);
        Assert.Empty(resolved.Players["p1"].Zones.Library);
    }

    /// <summary>Command Tower and Arcane Signet tap for a color of the commander's color identity, blue here.</summary>
    public static void CommanderMana(string name, bool isLand)
    {
        var card = Walk(name);
        var final = Passed(card).Final!;
        Assert.Equal(isLand, final.LandPlays.ContainsKey("p1"));
        Assert.Equal(["U"], Produced(final, Permanent(final, card).Id, GeneratedScenario.WithCommander));
    }

    /// <summary>Rain-Slicked Copse enters tapped, taps for green or blue, and cycles from hand for {2} to draw a card.</summary>
    public static void RainSlickedCopse()
    {
        var card = Walk("Rain-Slicked Copse");
        TapsFor(card, entersTapped: true, ["G", "U"]);
        var final = Passed(card).Final!;
        var game = ManaTestGames.Place(final, final.SnapshotBundle, "p1", Zone.Hand, TestCards.Card(card.OracleCardId));
        game = game with { ManaPools = game.ManaPools.SetItem("p1", new ManaPool { Colorless = 2 }) };
        var library = game.Players["p1"].Zones.Library.Length;
        var cycled = Resolve(AssertSuccess(GeneratedScenario.ApplyPublished(game, "p1", "activate:p1:hand:0:0")));

        Assert.Contains(cycled.Players["p1"].Zones.Graveyard, permanent => permanent.CardId == card.OracleCardId);
        Assert.Equal([Vanilla], cycled.Players["p1"].Zones.Hand.Select(static drawn => drawn.CardId));
        Assert.Equal(library - 1, cycled.Players["p1"].Zones.Library.Length);
    }

    /// <summary>Quandrix Campus enters tapped, taps for green or blue, and pays {4} and taps to scry 1.</summary>
    public static void QuandrixCampus()
    {
        var card = Walk("Quandrix Campus");
        TapsFor(card, entersTapped: true, ["G", "U"]);
        var final = Passed(card).Final!;
        var scried = ActivateAndResolve(final, Permanent(final, card).Id, 0, new ManaPool { Colorless = 4 });

        Assert.Single(Applied(scried, "scry"));
        Assert.True(Permanent(scried, card).Tapped);
        Assert.Equal(new ManaPool(), scried.ManaPoolOf("p1"));
    }

    public static void SolRing() => TapsFor(Walk("Sol Ring"), entersTapped: false, ["CC"]);

    /// <summary>Fellwar Stone taps for a color a land an opponent controls could produce: green from an opponent's Forest.</summary>
    public static void FellwarStone()
    {
        var card = Walk("Fellwar Stone");
        var final = Passed(card).Final!;
        Assert.Equal(
            ["G"],
            Produced(final, Permanent(final, card).Id, static game => ManaTestGames.Place(game, game.SnapshotBundle, "p2", Zone.Battlefield, TestCards.Card("generated-scenario-basic-g"))));
    }

    /// <summary>Voltaic Key pays {1} and taps to untap target artifact: itself, the only artifact.</summary>
    public static void VoltaicKey()
    {
        var card = Walk("Voltaic Key");
        var final = Passed(card).Final!;
        var untapped = ActivateAndResolve(final, Permanent(final, card).Id, 0, new ManaPool { Colorless = 1 });

        Assert.False(Permanent(untapped, card).Tapped);
        Assert.Single(Applied(untapped, "untap"));
        Assert.Equal(new ManaPool(), untapped.ManaPoolOf("p1"));
    }

    /// <summary>Elvish Mystic is a 1/1 that taps for green once it can tap.</summary>
    public static void ElvishMystic()
    {
        var card = Walk("Elvish Mystic");
        var final = Creature(card, 1, 1);
        Assert.Equal(["G"], Produced(final, Permanent(final, card).Id));
    }

    public static void VanillaCreature(string name, long power, long toughness) => Creature(Walk(name), power, toughness);

    public static void SkylineGull() => Creature(Walk("Skyline Gull"), 1, 1, "flying");

    /// <summary>Archive Courier is a 1/1 whose controller draws a card when it enters.</summary>
    public static void ArchiveCourier()
    {
        var final = Creature(Walk("Archive Courier"), 1, 1);
        Assert.Equal([Vanilla], final.Players["p1"].Zones.Hand.Select(static card => card.CardId));
        Assert.Equal(9, final.Players["p1"].Zones.Library.Length);
    }

    /// <summary>Verdant Mantle enters attached to a creature, which gets +2/+2.</summary>
    public static void VerdantMantle()
    {
        var card = Walk("Verdant Mantle");
        var final = Passed(card).Final!;
        var mantle = Permanent(final, card);
        var host = Assert.Single(final.Players["p1"].Zones.Battlefield, permanent => permanent.Id == mantle.AttachedToId);
        Assert.Equal((4L, 4L), (final.CurrentPower(host), final.CurrentToughness(host)));
    }

    /// <summary>Divination draws two cards and goes to the graveyard.</summary>
    public static void Divination()
    {
        var final = Passed(Walk("Divination")).Final!;
        Assert.Equal([Vanilla, Vanilla], final.Players["p1"].Zones.Hand.Select(static card => card.CardId));
        Assert.Contains(final.Players["p1"].Zones.Graveyard, static card => card.CardId == "divination");
    }

    /// <summary>Lightning Bolt deals 3 damage to the opponent or creature it targets.</summary>
    public static void LightningBolt()
    {
        var run = Passed(Walk("Lightning Bolt"));
        var target = run.Context!.Target!;
        if (run.Final!.Players.TryGetValue(target, out var player))
        {
            Assert.Equal(37, player.Life);
        }
        else
        {
            Assert.Contains(run.Final.Players["p2"].Zones.Graveyard, static card => card.CardId == Vanilla);
        }
    }

    /// <summary>Murder destroys an opponent's creature.</summary>
    public static void Murder()
    {
        var final = Passed(Walk("Murder")).Final!;
        Assert.Single(final.Players["p2"].Zones.Graveyard, static card => card.CardId == Vanilla);
        Assert.Single(final.Players["p2"].Zones.Battlefield, static card => card.CardId == Vanilla);
    }

    /// <summary>Counterspell counters another seat's spell, which goes to its owner's graveyard.</summary>
    public static void Counterspell()
    {
        var final = Passed(Walk("Counterspell")).Final!;
        Assert.Single(final.Players["p2"].Zones.Graveyard, static card => card.CardId == "generated-scenario-sorcery");
        Assert.Empty(final.Stack);
        Assert.Single(final.Events, static gameEvent => gameEvent.Type == GameEventTypes.StackItemResolved);
    }

    /// <summary>Night's Whisper draws two cards and costs its caster 2 life.</summary>
    public static void NightsWhisper()
    {
        var final = Passed(Walk("Night's Whisper")).Final!;
        Assert.Equal((2, 38L), (final.Players["p1"].Zones.Hand.Length, final.Players["p1"].Life));
    }

    /// <summary>Stroke of Genius makes its target draw X cards; the scenario casts it with X = 2.</summary>
    public static void StrokeOfGenius()
    {
        var run = Passed(Walk("Stroke of Genius"));
        Assert.Equal(2, run.Final!.Players[run.Context!.Target!].Zones.Hand.Length);
    }

    /// <summary>Swords to Plowshares exiles an opponent's 1/1, whose controller gains 1 life.</summary>
    public static void SwordsToPlowshares()
    {
        var final = Passed(Walk("Swords to Plowshares")).Final!;
        Assert.Single(final.Players["p2"].Zones.Exile, static card => card.CardId == Vanilla);
        Assert.Equal(41, final.Players["p2"].Life);
    }

    /// <summary>Infernal Grasp destroys an opponent's creature and costs its caster 2 life.</summary>
    public static void InfernalGrasp()
    {
        var final = Passed(Walk("Infernal Grasp")).Final!;
        Assert.Single(final.Players["p2"].Zones.Graveyard, static card => card.CardId == Vanilla);
        Assert.Equal(38, final.Players["p1"].Life);
    }

    /// <summary>Nature's Lore puts a Forest from the library onto the battlefield untapped.</summary>
    public static void NaturesLore()
    {
        var final = Passed(Walk("Nature's Lore")).Final!;
        Assert.Single(final.Players["p1"].Zones.Battlefield, static card => card.CardId == "generated-scenario-basic-g" && !card.Tapped);
    }
}
