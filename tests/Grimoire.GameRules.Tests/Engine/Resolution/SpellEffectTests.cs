using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Resolution.ResolutionTestGames;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Resolution;

/// <summary>
/// Capability-derived spells: sweepers, targeted removal, and card draw, including resolution-time
/// target checks and the commander replacement blocker.
/// </summary>
public sealed class SpellEffectTests
{
    private const string Commander = "p2:commander:0";

    private static readonly SnapshotBundle ChainReaction = CapabilityBundle(Spell(
        "chain-reaction",
        "Chain Reaction",
        "Sorcery",
        "{2}{R}{R}",
        "Chain Reaction deals X damage to each creature, where X is the number of creatures on the battlefield."));

    private static readonly SnapshotBundle Fumigate = CapabilityBundle(Spell(
        "fumigate", "Fumigate", "Sorcery", "{3}{W}{W}", "Destroy all creatures. You gain 1 life for each creature destroyed this way."));

    private static readonly SnapshotBundle WindsOfRath = CapabilityBundle(Spell(
        "winds-of-rath", "Winds of Rath", "Sorcery", "{3}{W}{W}", "Destroy all creatures that aren't enchanted. They can't be regenerated."));

    private static readonly SnapshotBundle Fracture = CapabilityBundle(Spell(
        "fracture", "Fracture", "Instant", "{W}{B}", "Destroy target artifact, enchantment, or planeswalker."));

    private static readonly SnapshotBundle InfernalGrasp = CapabilityBundle(Spell(
        "infernal-grasp", "Infernal Grasp", "Instant", "{1}{B}", "Destroy target creature. You lose 2 life."));

    private static readonly SnapshotBundle Swords = CapabilityBundle(Spell(
        "swords-to-plowshares", "Swords to Plowshares", "Instant", "{W}", "Exile target creature. Its controller gains life equal to its power."));

    private static readonly SnapshotBundle AnguishedUnmaking = CapabilityBundle(Spell(
        "anguished-unmaking", "Anguished Unmaking", "Instant", "{1}{W}{B}", "Exile target nonland permanent. You lose 3 life."));

    private static readonly SnapshotBundle NightsWhisper = CapabilityBundle(Spell(
        "nights-whisper", "Night's Whisper", "Sorcery", "{1}{B}", "You draw two cards and lose 2 life."));

    private static readonly SnapshotBundle SecretRendezvous = CapabilityBundle(Spell(
        "secret-rendezvous", "Secret Rendezvous", "Sorcery", "{1}{W}{W}", "You and target opponent each draw three cards."));

    private static readonly SnapshotBundle StrokeOfGenius = CapabilityBundle(Spell(
        "stroke-of-genius", "Stroke of Genius", "Instant", "{X}{2}{U}", "Target player draws X cards."));

    private static GameState SpellGame(string seed, SnapshotBundle bundle, string spellId, bool opponentLibrary = false) =>
        MainPhase(seed, Seats(Copies(spellId, opponentLibrary ? 12 : 8), opponentLibrary ? Copies(spellId, 12) : default), bundle);

    private static string FirstHandId(GameState game) => game.Players["p1"].Zones.Hand[0].Id;

    private static GameState Resolve(GameState game, Target? target = null, long? xValue = null) =>
        CastAndResolve(game, FirstHandId(game), target, xValue);

    [Fact]
    [Rule("608.2h")]
    [Rule("120.3e")]
    [Rule("704.5g")]
    public void ChainReactionCountsCreaturesAtResolutionAndSweepsThem()
    {
        var game = SpellGame("seed-chain-reaction", ChainReaction, "chain-reaction");
        game = WithBattlefield(game, "p1", Card("small-creature", Creature(2, 2)), Card("large-creature", Creature(5, 5)), Card("noncreature-artifact", Typed("Artifact")));
        game = WithBattlefield(game, "p2", Card("opposing-creature", Creature(3, 3)));
        Assert.Empty(TargetOptions(game, "p1", FirstHandId(game)));
        game = Cast(game, "p1", FirstHandId(game));
        game = WithBattlefield(game, "p3", Card("late-creature", Creature(1, 1)));

        game = TestGames.PassPriorityRound(game);

        Assert.Equal(["large-creature", "noncreature-artifact"], CardIds(game.Players["p1"].Zones.Battlefield));
        Assert.Equal(4, game.Players["p1"].Zones.Battlefield[0].Damage);
        Assert.Equal(["chain-reaction", "small-creature"], SortedCardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Equal(["opposing-creature"], CardIds(game.Players["p2"].Zones.Graveyard));
        Assert.Equal(["late-creature"], CardIds(game.Players["p3"].Zones.Graveyard));
        var applied = Assert.Single(Applied(game, "dynamic_damage"));
        Assert.Equal((RulesValue)4L, Detail(applied, "amount"));
        Assert.Equal((RulesValue)4L, Detail(applied, "target_count"));
        Assert.Empty(Events(game, GameEventTypes.CapabilityEffectDeferred));
    }

    [Fact]
    [Rule("701.8a")]
    [Rule("702.12b")]
    [Rule("704.5m")]
    [Rule("119.3")]
    public void FumigateDestroysCreaturesAndGainsLifePerCreatureDestroyed()
    {
        var game = SpellGame("seed-fumigate", Fumigate, "fumigate");
        game = WithBattlefield(game, "p1", Card("friendly-creature", Creature(2, 2)), Card("noncreature-artifact", Typed("Artifact")));
        game = WithBattlefield(game, "p2", Card("opposing-creature", Creature(3, 3)), Card("indestructible-creature", Indestructible(3, 3)));
        game = WithBattlefield(
            game,
            "p3",
            Card("attached-aura", Aura() with { Subtypes = [] }, attachedToId: "p3:battlefield:1"),
            Card("aura-host", Creature(1, 1)));

        game = Resolve(game);

        Assert.Equal(43, game.Players["p1"].Life);
        Assert.Equal(["noncreature-artifact"], CardIds(game.Players["p1"].Zones.Battlefield));
        Assert.Equal(["friendly-creature", "fumigate"], SortedCardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Equal(["opposing-creature"], CardIds(game.Players["p2"].Zones.Graveyard));
        Assert.Equal(["indestructible-creature"], CardIds(game.Players["p2"].Zones.Battlefield));
        Assert.Equal(["attached-aura", "aura-host"], SortedCardIds(game.Players["p3"].Zones.Graveyard));
        var action = Assert.Single(AttachmentActions(game));
        Assert.Equal("p3:battlefield:0", action.ObjectId);
        Assert.Equal((RulesValue)"attachment_put_into_graveyard", Detail(action, "action"));
        Assert.Equal((RulesValue)"missing_attachment_host", Detail(action, "reason"));
        var applied = Assert.Single(Applied(game, "destroy_all_creatures"));
        Assert.Equal((RulesValue)3L, Detail(applied, "destroyed_count"));
        Assert.Equal((RulesValue)3L, Detail(applied, "life_gained"));
        Assert.True(HasEvent(game, GameEventTypes.LifeGained, ("amount", 3L)));
        Assert.Empty(Events(game, GameEventTypes.CapabilityEffectDeferred));
    }

    [Fact]
    [Rule("701.8a")]
    public void ASweeperRecordsEachDestroyedCreatureConsecutivelyBeforeItsSummary()
    {
        var game = SpellGame("seed-zone-sweeper", Fumigate, "fumigate");
        game = WithBattlefield(game, "p1", Card("friendly-creature", Creature(2, 2)));
        game = WithBattlefield(game, "p2", Card("opposing-creature", Creature(3, 3)));
        game = WithBattlefield(game, "p3", Card("third-creature", Creature(1, 1)));
        game = Cast(game, "p1", FirstHandId(game));
        var before = game;

        game = TestGames.PassPriorityRound(game);

        var destroyed = EventAssert.Since(game, before.Events.Count, GameEventTypes.ObjectZoneChanged)
            .Where(static gameEvent => Detail(gameEvent, "reason") == (RulesValue)"destroyed")
            .ToImmutableArray();
        Assert.Equal(3, destroyed.Length);
        EventAssert.ZoneChanged(destroyed[0], "p1:battlefield:0", "friendly-creature", "p1", "p1", Zone.Battlefield, Zone.Graveyard, ZoneChangeReason.Destroyed);
        EventAssert.ZoneChanged(destroyed[1], "p2:battlefield:0", "opposing-creature", "p2", "p2", Zone.Battlefield, Zone.Graveyard, ZoneChangeReason.Destroyed);
        EventAssert.ZoneChanged(destroyed[2], "p3:battlefield:0", "third-creature", "p3", "p3", Zone.Battlefield, Zone.Graveyard, ZoneChangeReason.Destroyed);
        Assert.Equal([destroyed[0].Index, destroyed[0].Index + 1, destroyed[0].Index + 2], destroyed.Select(static gameEvent => gameEvent.Index));
        var applied = Assert.Single(Applied(game, "destroy_all_creatures"));
        Assert.True(destroyed[2].Index < applied.Index);
        Assert.All(destroyed, gameEvent => Assert.Equal(applied.Cause, gameEvent.Cause));
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("120.3e")]
    public void AMassDamageEffectRecordsEachCreaturesDamageConsecutivelyBeforeItsSummary()
    {
        var game = SpellGame("seed-damage-mass", ChainReaction, "chain-reaction");
        game = WithBattlefield(game, "p1", Card("small-creature", Creature(2, 2)), Card("large-creature", Creature(5, 5)));
        game = WithBattlefield(game, "p2", Card("opposing-creature", Creature(3, 3)));
        game = WithBattlefield(game, "p3", Card("third-creature", Creature(1, 1)));
        game = Cast(game, "p1", FirstHandId(game));
        var before = game;

        game = TestGames.PassPriorityRound(game);

        var damage = EventAssert.Since(game, before.Events.Count, GameEventTypes.DamageDealt);
        Assert.Equal(4, damage.Length);
        Assert.Equal(
            ["p1:battlefield:0", "p1:battlefield:1", "p2:battlefield:0", "p3:battlefield:0"],
            damage.Select(static gameEvent => gameEvent.ObjectId!).Order(StringComparer.Ordinal));
        foreach (var gameEvent in damage)
        {
            var (cardId, controllerId) = gameEvent.ObjectId switch
            {
                "p1:battlefield:0" => ("small-creature", "p1"),
                "p1:battlefield:1" => ("large-creature", "p1"),
                "p2:battlefield:0" => ("opposing-creature", "p2"),
                _ => ("third-creature", "p3"),
            };
            EventAssert.DamagedObject(gameEvent, gameEvent.ObjectId!, cardId, controllerId, 4, combat: false);
        }

        var applied = Assert.Single(Applied(game, "dynamic_damage"));
        Assert.Equal(
            [damage[0].Index, damage[0].Index + 1, damage[0].Index + 2, damage[0].Index + 3, applied.Index],
            [.. damage.Select(static gameEvent => gameEvent.Index), applied.Index]);
        Assert.All(damage, gameEvent => Assert.Equal(applied.Cause, gameEvent.Cause));
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("701.13a")]
    [Rule("119.3")]
    public void AnExileEffectRecordsTheExiledCreatureBeforeTheLifeGainAndItsSummary()
    {
        var game = SpellGame("seed-zone-exile", Swords, "swords-to-plowshares");
        game = WithBattlefield(game, "p2", Card("target-creature", Creature(5, 5)));
        game = Cast(game, "p1", FirstHandId(game), ObjectTarget("p2:battlefield:0"));
        var before = game;

        game = TestGames.PassPriorityRound(game);

        var exiled = EventAssert.ZoneChangeOf(game, "p2:battlefield:0", before.Events.Count);
        EventAssert.ZoneChanged(exiled, "p2:battlefield:0", "target-creature", "p2", "p2", Zone.Battlefield, Zone.Exile, ZoneChangeReason.Exiled);
        var gained = Assert.Single(EventAssert.Since(game, before.Events.Count, GameEventTypes.LifeGained));
        EventAssert.LifeChanged(gained, GameEventTypes.LifeGained, "p2", 5);
        var applied = Assert.Single(Applied(game, "exile"));
        Assert.Equal((exiled.Index + 1, exiled.Index + 2), (gained.Index, applied.Index));
        Assert.All([exiled.Cause, gained.Cause], cause => Assert.Equal(applied.Cause, cause));
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("121.1")]
    [Rule("119.3")]
    public void ACardDrawnByAnEffectKeepsItsDrawEventAndHasNoZoneChange()
    {
        var game = MainPhase("seed-zone-draw", Seats(Copies("nights-whisper", 12)), NightsWhisper);
        game = Cast(game, "p1", FirstHandId(game));
        var before = game;

        game = TestGames.PassPriorityRound(game);

        Assert.Equal(2, EventAssert.Since(game, before.Events.Count, GameEventTypes.CardDrawn).Length);
        var moved = Assert.Single(EventAssert.Since(game, before.Events.Count, GameEventTypes.ObjectZoneChanged));
        Assert.Equal((RulesValue)"resolved", Detail(moved, "reason"));
        EventAssert.LifeChanged(Assert.Single(EventAssert.Since(game, before.Events.Count, GameEventTypes.LifeLost)), GameEventTypes.LifeLost, "p1", 2);
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("903.9a")]
    public void FumigateDefersInsteadOfDestroyingACommander()
    {
        var game = SpellGame("seed-fumigate-commander", Fumigate, "fumigate");
        game = WithBattlefield(game, "p1", Card("friendly-creature", Creature(2, 2)));
        game = WithBattlefield(game, "p2", Card("commander-creature", Creature(3, 3), commanderDesignationId: Commander));

        game = Resolve(game);

        Assert.Equal(["friendly-creature"], CardIds(game.Players["p1"].Zones.Battlefield));
        Assert.Equal(["commander-creature"], CardIds(game.Players["p2"].Zones.Battlefield));
        Assert.Equal(40, game.Players["p1"].Life);
        AssertCommanderDeferral(game, "destroy_all_creatures");
        Assert.Empty(Applied(game, "destroy_all_creatures"));
    }

    [Fact]
    [Rule("701.8a")]
    [Rule("704.5n")]
    public void WindsOfRathDestroysOnlyUnenchantedCreatures()
    {
        var game = SpellGame("seed-winds-of-rath", WindsOfRath, "winds-of-rath");
        game = WithBattlefield(game, "p1", Card("friendly-creature", Creature(2, 2)), Card("noncreature-artifact", Typed("Artifact")));
        game = WithBattlefield(game, "p2", Card("opposing-creature", Creature(3, 3)));
        game = WithBattlefield(
            game,
            "p3",
            Card("attached-aura", Aura(), attachedToId: "p3:battlefield:1"),
            Card("aura-host", Creature(1, 1)),
            Card("attached-equipment", TestCards.Attachment() with { CardTypes = ["Artifact"], Subtypes = ["Equipment"] }, attachedToId: "p3:battlefield:3"),
            Card("equipment-host", Creature(1, 1)));

        game = Resolve(game);

        Assert.Equal(40, game.Players["p1"].Life);
        Assert.Equal(["noncreature-artifact"], CardIds(game.Players["p1"].Zones.Battlefield));
        Assert.Equal(["friendly-creature", "winds-of-rath"], SortedCardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Equal(["opposing-creature"], CardIds(game.Players["p2"].Zones.Graveyard));
        var survivors = game.Players["p3"].Zones.Battlefield;
        Assert.Equal(["attached-aura", "aura-host", "attached-equipment"], CardIds(survivors));
        Assert.Equal("p3:battlefield:1", survivors[0].AttachedToId);
        Assert.Null(survivors[2].AttachedToId);
        Assert.Equal(["equipment-host"], CardIds(game.Players["p3"].Zones.Graveyard));
        var action = Assert.Single(AttachmentActions(game));
        Assert.Equal("p3:battlefield:2", action.ObjectId);
        Assert.Equal((RulesValue)"attachment_detached", Detail(action, "action"));
        var applied = Assert.Single(Applied(game, "destroy_all_creatures"));
        Assert.Equal((RulesValue)"unenchanted_creatures", Detail(applied, "scope"));
        Assert.Equal((RulesValue)3L, Detail(applied, "destroyed_count"));
        Assert.Equal((RulesValue)0L, Detail(applied, "life_gained"));
        Assert.Equal((RulesValue)"prevented", Detail(applied, "regeneration"));
        Assert.Empty(Events(game, GameEventTypes.LifeGained));
        Assert.Empty(Events(game, GameEventTypes.CapabilityEffectDeferred));
    }

    [Fact]
    [Rule("903.9a")]
    [Rule("701.8a")]
    public void WindsOfRathDefersOnlyForAffectedCommanders()
    {
        var game = SpellGame("seed-winds-of-rath-commander", WindsOfRath, "winds-of-rath");
        game = WithBattlefield(game, "p1", Card("friendly-creature", Creature(2, 2)));
        game = WithBattlefield(game, "p2", Card("unenchanted-commander", Creature(3, 3), commanderDesignationId: Commander));

        game = Resolve(game);

        Assert.Equal(["friendly-creature"], CardIds(game.Players["p1"].Zones.Battlefield));
        Assert.Equal(["unenchanted-commander"], CardIds(game.Players["p2"].Zones.Battlefield));
        AssertCommanderDeferral(game, "destroy_all_creatures");
        Assert.Empty(Applied(game, "destroy_all_creatures"));

        var enchanted = SpellGame("seed-winds-of-rath-enchanted-commander", WindsOfRath, "winds-of-rath");
        enchanted = WithBattlefield(enchanted, "p1", Card("friendly-creature", Creature(2, 2)));
        enchanted = WithBattlefield(
            enchanted,
            "p2",
            Card("commander-aura", Aura(), attachedToId: "p2:battlefield:1"),
            Card("enchanted-commander", Creature(3, 3), commanderDesignationId: Commander));

        enchanted = Resolve(enchanted);

        Assert.Equal(["friendly-creature", "winds-of-rath"], SortedCardIds(enchanted.Players["p1"].Zones.Graveyard));
        Assert.Equal(["commander-aura", "enchanted-commander"], CardIds(enchanted.Players["p2"].Zones.Battlefield));
        Assert.Equal("p2:battlefield:1", enchanted.Players["p2"].Zones.Battlefield[0].AttachedToId);
        var applied = Assert.Single(Applied(enchanted, "destroy_all_creatures"));
        Assert.Equal((RulesValue)1L, Detail(applied, "destroyed_count"));
        Assert.Empty(Events(enchanted, GameEventTypes.CapabilityEffectDeferred));
    }

    [Fact]
    [Rule("601.2c")]
    [Rule("701.8a")]
    public void FractureDestroysOnlyArtifactEnchantmentOrPlaneswalkerTargets()
    {
        var game = SpellGame("seed-fracture", Fracture, "fracture");
        game = WithBattlefield(
            game,
            "p2",
            Card("creature-only", Creature(2, 2)),
            Card("artifact", Typed("Artifact")),
            Card("enchantment", Typed("Enchantment")),
            Card("planeswalker", Typed("Planeswalker")),
            Card("land", TestCards.Land()));

        Assert.Equal(["p2:battlefield:1", "p2:battlefield:2", "p2:battlefield:3"], TargetIds(game, "p1", FirstHandId(game)));

        game = Resolve(game, ObjectTarget("p2:battlefield:1"));

        Assert.Equal(["creature-only", "enchantment", "planeswalker", "land"], CardIds(game.Players["p2"].Zones.Battlefield));
        Assert.Equal(["artifact"], CardIds(game.Players["p2"].Zones.Graveyard));
        Assert.Equal(["fracture"], CardIds(game.Players["p1"].Zones.Graveyard));
        var applied = Assert.Single(Applied(game, "destroy"));
        Assert.Equal((RulesValue)"artifact_enchantment_or_planeswalker", Detail(applied, "target"));
        Assert.Equal((RulesValue)"p2:battlefield:1", Detail(applied, "target_id"));
        Assert.Empty(Events(game, GameEventTypes.CapabilityEffectDeferred));
    }

    [Fact]
    [Rule("608.2b")]
    public void FractureRechecksTheTargetKindAtResolution()
    {
        var game = SpellGame("seed-fracture-invalid-target", Fracture, "fracture");
        game = WithBattlefield(game, "p2", Card("formerly-artifact", Typed("Artifact")));
        Assert.Equal(["p2:battlefield:0"], TargetIds(game, "p1", FirstHandId(game)));
        game = Cast(game, "p1", FirstHandId(game), ObjectTarget("p2:battlefield:0"));
        game = EditBattlefield(game, "p2", "p2:battlefield:0", static card => card with { Characteristics = Creature(2, 2) });

        game = TestGames.PassPriorityRound(game);

        Assert.Equal(["formerly-artifact"], CardIds(game.Players["p2"].Zones.Battlefield));
        Assert.Empty(game.Players["p2"].Zones.Graveyard);
        Assert.Equal(["fracture"], CardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Equal((RulesValue)"target_missing", Detail(Assert.Single(Deferred(game, "destroy")), "reason"));
    }

    [Fact]
    [Rule("701.8a")]
    [Rule("119.3")]
    public void InfernalGraspDestroysACreatureAndLosesLife()
    {
        var game = SpellGame("seed-infernal-grasp", InfernalGrasp, "infernal-grasp");
        game = WithBattlefield(game, "p2", Card("target-creature", Creature(2, 2)), Card("artifact", Typed("Artifact")));
        Assert.Equal(["p2:battlefield:0"], TargetIds(game, "p1", FirstHandId(game)));

        game = Resolve(game, ObjectTarget("p2:battlefield:0"));

        Assert.Equal(["artifact"], CardIds(game.Players["p2"].Zones.Battlefield));
        Assert.Equal(["target-creature"], CardIds(game.Players["p2"].Zones.Graveyard));
        Assert.Equal(["infernal-grasp"], CardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Equal(38, game.Players["p1"].Life);
        var destroy = Assert.Single(Applied(game, "destroy"));
        Assert.Equal((RulesValue)"creature", Detail(destroy, "target"));
        Assert.Equal((RulesValue)"p2:battlefield:0", Detail(destroy, "target_id"));
        Assert.Contains(Events(game, GameEventTypes.LifeLost), static gameEvent => gameEvent.PlayerId == "p1" && Detail(gameEvent, "amount") == (RulesValue)2L);
        Assert.Equal((RulesValue)2L, Detail(Assert.Single(Applied(game, "lose_life")), "amount"));
        Assert.Empty(Events(game, GameEventTypes.CapabilityEffectDeferred));
    }

    [Fact]
    [Rule("608.2b")]
    public void InfernalGraspSkipsTheLifeLossWhenTheTargetBecomesIllegal()
    {
        var game = SpellGame("seed-infernal-grasp-invalid-target", InfernalGrasp, "infernal-grasp");
        game = WithBattlefield(game, "p2", Card("formerly-creature", Creature(2, 2)));
        game = Cast(game, "p1", FirstHandId(game), ObjectTarget("p2:battlefield:0"));
        game = EditBattlefield(game, "p2", "p2:battlefield:0", static card => card with { Characteristics = Typed("Artifact") });

        game = TestGames.PassPriorityRound(game);

        Assert.Equal(["formerly-creature"], CardIds(game.Players["p2"].Zones.Battlefield));
        Assert.Empty(game.Players["p2"].Zones.Graveyard);
        Assert.Equal(["infernal-grasp"], CardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Equal(40, game.Players["p1"].Life);
        Assert.Equal((RulesValue)"target_missing", Detail(Assert.Single(Deferred(game, "destroy")), "reason"));
        Assert.Empty(Events(game, GameEventTypes.LifeLost));
        Assert.Empty(Applied(game, "lose_life"));
    }

    [Fact]
    [Rule("903.9a")]
    public void InfernalGraspDefersInsteadOfDestroyingACommander()
    {
        var game = SpellGame("seed-infernal-grasp-commander", InfernalGrasp, "infernal-grasp");
        game = WithBattlefield(game, "p2", Card("commander-creature", Creature(3, 3), commanderDesignationId: Commander));

        game = Resolve(game, ObjectTarget("p2:battlefield:0"));

        Assert.Equal(["commander-creature"], CardIds(game.Players["p2"].Zones.Battlefield));
        Assert.Empty(game.Players["p2"].Zones.Graveyard);
        Assert.Equal(["infernal-grasp"], CardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Equal(40, game.Players["p1"].Life);
        var deferred = AssertCommanderDeferral(game, "destroy");
        Assert.Equal((RulesValue)"p2:battlefield:0", Detail(deferred, "target_id"));
        Assert.Empty(Events(game, GameEventTypes.LifeLost));
    }

    [Fact]
    [Rule("701.13a")]
    [Rule("119.3")]
    public void SwordsToPlowsharesExilesACreatureAndItsControllerGainsLifeEqualToItsPower()
    {
        var game = SpellGame("seed-swords", Swords, "swords-to-plowshares");
        game = WithBattlefield(game, "p2", Card("target-creature", Creature(5, 5)), Card("artifact", Typed("Artifact")));
        Assert.Equal(["p2:battlefield:0"], TargetIds(game, "p1", FirstHandId(game)));

        game = Resolve(game, ObjectTarget("p2:battlefield:0"));

        Assert.Equal(["artifact"], CardIds(game.Players["p2"].Zones.Battlefield));
        Assert.Equal(["target-creature"], CardIds(game.Players["p2"].Zones.Exile));
        Assert.Equal(["swords-to-plowshares"], CardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Equal(45, game.Players["p2"].Life);
        var applied = Assert.Single(Applied(game, "exile"));
        Assert.Equal((RulesValue)"creature", Detail(applied, "target"));
        Assert.Equal((RulesValue)"p2:battlefield:0", Detail(applied, "target_id"));
        Assert.Equal((RulesValue)"p2", Detail(applied, "life_gain_player_id"));
        Assert.Equal((RulesValue)5L, Detail(applied, "life_gained"));
        Assert.Contains(Events(game, GameEventTypes.LifeGained), static gameEvent => gameEvent.PlayerId == "p2" && Detail(gameEvent, "amount") == (RulesValue)5L);
        Assert.Empty(Events(game, GameEventTypes.CapabilityEffectDeferred));
    }

    [Fact]
    [Rule("701.13a")]
    [Rule("702.12b")]
    public void SwordsToPlowsharesExilesIndestructibleCreatures()
    {
        var game = SpellGame("seed-swords-indestructible", Swords, "swords-to-plowshares");
        game = WithBattlefield(game, "p2", Card("indestructible-creature", Indestructible(4, 4)));

        game = Resolve(game, ObjectTarget("p2:battlefield:0"));

        Assert.Empty(game.Players["p2"].Zones.Battlefield);
        Assert.Equal(["indestructible-creature"], CardIds(game.Players["p2"].Zones.Exile));
        Assert.Equal(44, game.Players["p2"].Life);
        Assert.False(Detail(Assert.Single(Applied(game, "exile")), "prevented_by") is RulesText);
    }

    [Fact]
    [Rule("704.5m")]
    [Rule("117.5")]
    public void SwordsToPlowsharesAppliesAuraCleanupBeforePriorityResumes()
    {
        var game = SpellGame("seed-swords-aura-cleanup", Swords, "swords-to-plowshares");
        game = WithBattlefield(game, "p2", Card("test-aura", Aura(), attachedToId: "p2:battlefield:1"), Card("host-creature", Creature(2, 2)));

        game = Resolve(game, ObjectTarget("p2:battlefield:1"));

        Assert.Empty(game.Players["p2"].Zones.Battlefield);
        Assert.Equal(["host-creature"], CardIds(game.Players["p2"].Zones.Exile));
        var aura = Assert.Single(game.Players["p2"].Zones.Graveyard);
        Assert.Equal(("test-aura", Zone.Graveyard), (aura.CardId, aura.Zone));
        Assert.Null(aura.AttachedToId);
        var action = Assert.Single(AttachmentActions(game));
        Assert.Equal("p2:battlefield:0", action.ObjectId);
        Assert.Equal((RulesValue)"attachment_put_into_graveyard", Detail(action, "action"));
        Assert.Equal((RulesValue)"p2:battlefield:1", Detail(action, "attached_to_id"));
    }

    [Fact]
    [Rule("608.2b")]
    public void SwordsToPlowsharesRechecksTheTargetKindAtResolution()
    {
        var game = SpellGame("seed-swords-invalid-target", Swords, "swords-to-plowshares");
        game = WithBattlefield(game, "p2", Card("formerly-creature", Creature(4, 4)));
        game = Cast(game, "p1", FirstHandId(game), ObjectTarget("p2:battlefield:0"));
        game = EditBattlefield(game, "p2", "p2:battlefield:0", static card => card with { Characteristics = Typed("Artifact") });

        game = TestGames.PassPriorityRound(game);

        Assert.Equal(["formerly-creature"], CardIds(game.Players["p2"].Zones.Battlefield));
        Assert.Empty(game.Players["p2"].Zones.Exile);
        Assert.Equal(["swords-to-plowshares"], CardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Equal(40, game.Players["p2"].Life);
        Assert.Equal((RulesValue)"target_missing", Detail(Assert.Single(Deferred(game, "exile")), "reason"));
        Assert.Empty(Events(game, GameEventTypes.LifeGained));
    }

    [Fact]
    [Rule("903.9a")]
    public void SwordsToPlowsharesDefersInsteadOfExilingACommander()
    {
        var game = SpellGame("seed-swords-commander", Swords, "swords-to-plowshares");
        game = WithBattlefield(game, "p2", Card("commander-creature", Creature(3, 3), commanderDesignationId: Commander));

        game = Resolve(game, ObjectTarget("p2:battlefield:0"));

        Assert.Equal(["commander-creature"], CardIds(game.Players["p2"].Zones.Battlefield));
        Assert.Empty(game.Players["p2"].Zones.Exile);
        Assert.Equal(40, game.Players["p2"].Life);
        AssertCommanderDeferral(game, "exile");
        Assert.Empty(Events(game, GameEventTypes.LifeGained));
    }

    [Fact]
    [Rule("601.2c")]
    [Rule("701.13a")]
    [Rule("119.3")]
    public void AnguishedUnmakingExilesANonlandPermanentAndLosesLife()
    {
        var game = SpellGame("seed-anguished", AnguishedUnmaking, "anguished-unmaking");
        game = WithBattlefield(
            game,
            "p2",
            Card("target-artifact", Typed("Artifact")),
            Card("target-enchantment", Typed("Enchantment")),
            Card("target-planeswalker", Typed("Planeswalker")),
            Card("target-land", TestCards.Land()),
            Card("target-land-flagged", Typed("Artifact") with { IsLand = true }));

        Assert.Equal(["p2:battlefield:0", "p2:battlefield:1", "p2:battlefield:2"], TargetIds(game, "p1", FirstHandId(game)));

        game = Resolve(game, ObjectTarget("p2:battlefield:0"));

        Assert.Equal(["target-enchantment", "target-planeswalker", "target-land", "target-land-flagged"], CardIds(game.Players["p2"].Zones.Battlefield));
        Assert.Equal(["target-artifact"], CardIds(game.Players["p2"].Zones.Exile));
        Assert.Equal(["anguished-unmaking"], CardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Equal(37, game.Players["p1"].Life);
        var applied = Assert.Single(Applied(game, "exile"));
        Assert.Equal((RulesValue)"nonland_permanent", Detail(applied, "target"));
        Assert.Equal((RulesValue)0L, Detail(applied, "life_gained"));
        Assert.Contains(Events(game, GameEventTypes.LifeLost), static gameEvent => gameEvent.PlayerId == "p1" && Detail(gameEvent, "amount") == (RulesValue)3L);
        Assert.Equal((RulesValue)3L, Detail(Assert.Single(Applied(game, "lose_life")), "amount"));
        Assert.Empty(Events(game, GameEventTypes.CapabilityEffectDeferred));
    }

    [Fact]
    [Rule("608.2b")]
    public void AnguishedUnmakingRechecksTheNonlandTargetAtResolution()
    {
        var game = SpellGame("seed-anguished-invalid-target", AnguishedUnmaking, "anguished-unmaking");
        game = WithBattlefield(game, "p2", Card("formerly-artifact", Typed("Artifact")));
        game = Cast(game, "p1", FirstHandId(game), ObjectTarget("p2:battlefield:0"));
        game = EditBattlefield(game, "p2", "p2:battlefield:0", static card => card with { Characteristics = Typed("Artifact") with { IsLand = true } });

        game = TestGames.PassPriorityRound(game);

        Assert.Equal(["formerly-artifact"], CardIds(game.Players["p2"].Zones.Battlefield));
        Assert.Empty(game.Players["p2"].Zones.Exile);
        Assert.Equal(["anguished-unmaking"], CardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Equal(40, game.Players["p1"].Life);
        Assert.Equal((RulesValue)"target_missing", Detail(Assert.Single(Deferred(game, "exile")), "reason"));
        Assert.Empty(Events(game, GameEventTypes.LifeLost));
        Assert.Empty(Applied(game, "lose_life"));
    }

    [Fact]
    [Rule("903.9a")]
    public void AnguishedUnmakingDefersInsteadOfExilingACommander()
    {
        var game = SpellGame("seed-anguished-commander", AnguishedUnmaking, "anguished-unmaking");
        game = WithBattlefield(game, "p2", Card("commander-artifact", Creature(2, 2) with { CardTypes = ["Artifact", "Creature"] }, commanderDesignationId: Commander));

        game = Resolve(game, ObjectTarget("p2:battlefield:0"));

        Assert.Equal(["commander-artifact"], CardIds(game.Players["p2"].Zones.Battlefield));
        Assert.Empty(game.Players["p2"].Zones.Exile);
        Assert.Equal(40, game.Players["p1"].Life);
        AssertCommanderDeferral(game, "exile");
        Assert.Empty(Events(game, GameEventTypes.LifeLost));
    }

    [Fact]
    [Rule("121.1")]
    [Rule("119.3")]
    [Rule("704.5a")]
    public void NightsWhisperDrawsTwoCardsAndLosesLife()
    {
        var game = MainPhase("seed-night-whisper", Seats(Copies("nights-whisper", 12)), NightsWhisper);

        game = Resolve(game);

        Assert.Equal(9, game.Players["p1"].Zones.Hand.Length);
        Assert.Equal(2, game.Players["p1"].Zones.Library.Length);
        Assert.Equal(["nights-whisper"], CardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Equal(38, game.Players["p1"].Life);
        Assert.Equal((RulesValue)2L, Detail(Assert.Single(Applied(game, "draw_cards")), "amount"));
        Assert.Contains(Events(game, GameEventTypes.LifeLost), static gameEvent => gameEvent.PlayerId == "p1" && Detail(gameEvent, "amount") == (RulesValue)2L);
        Assert.Equal((RulesValue)2L, Detail(Assert.Single(Applied(game, "lose_life")), "amount"));
        Assert.False(game.Players["p1"].HasLost);
        Assert.Empty(Events(game, GameEventTypes.CapabilityEffectDeferred));

        var losing = WithHand(
            game,
            "p1",
            Card("nights-whisper", SpellWith("Sorcery", new DrawCardsEffect(2, false, "controller", null), new LoseLifeEffect(2, "controller"))));
        losing = WithPlayer(losing, "p1", static player => player with { Life = 2 });

        losing = CastAndResolve(losing, "p1:hand:0");

        Assert.Equal(0, losing.Players["p1"].Life);
        Assert.True(losing.Players["p1"].HasLost);
        Assert.Contains(
            Events(losing, GameEventTypes.StateBasedActionApplied),
            static gameEvent => gameEvent.PlayerId == "p1" && Detail(gameEvent, "action") == (RulesValue)"player_lost");
    }

    [Fact]
    [Rule("601.2c")]
    [Rule("121.1")]
    public void SecretRendezvousTargetsAnOpponentAndBothPlayersDraw()
    {
        var game = SpellGame("seed-secret-rendezvous", SecretRendezvous, "secret-rendezvous", opponentLibrary: true);
        var options = TargetOptions(game, "p1", FirstHandId(game));
        Assert.Equal(["p2", "p3", "p4"], options.Select(static target => target.Id));
        Assert.All(options, static target => Assert.Equal(TargetType.Player, target.Type));

        game = Resolve(game, PlayerTarget("p2"));

        Assert.Equal((10, 1), (game.Players["p1"].Zones.Hand.Length, game.Players["p1"].Zones.Library.Length));
        Assert.Equal((10, 2), (game.Players["p2"].Zones.Hand.Length, game.Players["p2"].Zones.Library.Length));
        Assert.Equal(["secret-rendezvous"], CardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Equal(3, Events(game, GameEventTypes.CardDrawn).Count(static gameEvent => gameEvent.PlayerId == "p1" && Detail(gameEvent, "source") == (RulesValue)"effect"));
        Assert.Equal(3, Events(game, GameEventTypes.CardDrawn).Count(static gameEvent => gameEvent.PlayerId == "p2" && Detail(gameEvent, "source") == (RulesValue)"effect"));
        Assert.Equal(["p1", "p2"], Applied(game, "draw_cards").Select(static gameEvent => gameEvent.PlayerId));
        Assert.All(Applied(game, "draw_cards"), static gameEvent => Assert.Equal((RulesValue)3L, Detail(gameEvent, "amount")));
        Assert.Empty(Events(game, GameEventTypes.CapabilityEffectDeferred));
    }

    [Fact]
    [Rule("608.2b")]
    public void SecretRendezvousDefersEveryDrawWhenTheTargetOpponentIsIllegal()
    {
        var game = SpellGame("seed-secret-rendezvous-lost-target", SecretRendezvous, "secret-rendezvous", opponentLibrary: true);
        game = Cast(game, "p1", FirstHandId(game), PlayerTarget("p2"));
        game = WithPlayer(game, "p2", static player => player with { HasLost = true });

        game = TestGames.PassPriorityRound(game);

        Assert.Equal((7, 4), (game.Players["p1"].Zones.Hand.Length, game.Players["p1"].Zones.Library.Length));
        Assert.Equal((7, 5), (game.Players["p2"].Zones.Hand.Length, game.Players["p2"].Zones.Library.Length));
        Assert.Equal(["secret-rendezvous"], CardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Equal((RulesValue)"target_missing", Detail(Assert.Single(Deferred(game, "draw_cards")), "reason"));
        Assert.Empty(Applied(game, "draw_cards"));
    }

    [Fact]
    [Rule("107.3a")]
    [Rule("121.1")]
    public void StrokeOfGeniusDrawsXCardsForTheTargetPlayer()
    {
        // The cast-time X checks (x_value_required, invalid_x_value, mana) belong to the cast family.
        var game = SpellGame("seed-stroke-of-genius", StrokeOfGenius, "stroke-of-genius", opponentLibrary: true);
        Assert.Equal(["p1", "p2", "p3", "p4"], TargetIds(game, "p1", FirstHandId(game)));

        var zero = Resolve(game, PlayerTarget("p1"), xValue: 0);

        Assert.Equal(4, zero.Players["p1"].Zones.Library.Length);
        Assert.Equal(["stroke-of-genius"], CardIds(zero.Players["p1"].Zones.Graveyard));
        Assert.DoesNotContain(Events(zero, GameEventTypes.CardDrawn), static gameEvent => Detail(gameEvent, "source") == (RulesValue)"effect");
        var appliedZero = Assert.Single(Applied(zero, "draw_cards"));
        Assert.Equal(("p1", (RulesValue)0L), (appliedZero.PlayerId, Detail(appliedZero, "amount")));
        Assert.Empty(Events(zero, GameEventTypes.CapabilityEffectDeferred));

        var three = Resolve(game, PlayerTarget("p1"), xValue: 3);

        Assert.Equal((10, 1), (three.Players["p1"].Zones.Hand.Length, three.Players["p1"].Zones.Library.Length));
        Assert.Equal(7, three.Players["p2"].Zones.Hand.Length);
        Assert.Equal(3, Events(three, GameEventTypes.CardDrawn).Count(static gameEvent => gameEvent.PlayerId == "p1" && Detail(gameEvent, "source") == (RulesValue)"effect"));
        Assert.Equal((RulesValue)3L, Detail(Assert.Single(Applied(three, "draw_cards")), "amount"));

        var missingX = Resolve(game, PlayerTarget("p1"));
        Assert.Equal((RulesValue)"x_value_missing", Detail(Assert.Single(Deferred(missingX, "draw_cards")), "reason"));
    }

    [Fact]
    [Rule("608.2b")]
    public void StrokeOfGeniusDefersTheDrawWhenTheTargetPlayerIsIllegal()
    {
        var game = SpellGame("seed-stroke-lost-target", StrokeOfGenius, "stroke-of-genius", opponentLibrary: true);
        game = Cast(game, "p1", FirstHandId(game), PlayerTarget("p2"), xValue: 2);
        game = WithPlayer(game, "p2", static player => player with { HasLost = true });

        game = TestGames.PassPriorityRound(game);

        Assert.Equal((7, 5), (game.Players["p2"].Zones.Hand.Length, game.Players["p2"].Zones.Library.Length));
        Assert.Equal(["stroke-of-genius"], CardIds(game.Players["p1"].Zones.Graveyard));
        Assert.Equal((RulesValue)"target_missing", Detail(Assert.Single(Deferred(game, "draw_cards")), "reason"));
        Assert.Empty(Applied(game, "draw_cards"));
    }

    [Fact]
    [Rule("121.4")]
    [Rule("704.3")]
    [Rule("704.5b")]
    [Rule("117.5")]
    public void EffectDrawsFromAnEmptyLibraryMakeThePlayerLoseBeforeAnyoneGetsPriority()
    {
        // A draw-only spell: no life loss or other effect asks for a state-based check at resolution,
        // so the loss comes from the check before priority (rule 704.3).
        var game = MainPhase("seed-effect-empty-draw", Seats(Copies("blank", 8)));
        game = WithHand(game, "p1", Card("divination", SpellWith("Sorcery", new DrawCardsEffect(2, false, "controller", null))));
        Assert.Empty(game.Players["p1"].Zones.Library);

        game = Resolve(game);

        Assert.Equal(["empty_library", "empty_library"], Events(game, GameEventTypes.DrawEffectFailed).Select(static gameEvent => ((RulesText)Detail(gameEvent, "reason")).Value));
        Assert.True(game.Players["p1"].HasLost);
        Assert.Contains(
            Events(game, GameEventTypes.StateBasedActionApplied),
            static gameEvent => gameEvent.PlayerId == "p1" && Detail(gameEvent, "action") == (RulesValue)"empty_library_draw_loss");
        Assert.Equal(GameEventTypes.StateBasedActionsChecked, game.Events[^1].Type);
        Assert.Equal("p2", game.PriorityPlayerId);
    }

    private static GameEvent AssertCommanderDeferral(GameState game, string effect)
    {
        var deferred = Assert.Single(Deferred(game, effect));
        Assert.Equal((RulesValue)DeferredEffectReasons.CommanderReplacementRequired, Detail(deferred, "reason"));
        Assert.Equal((RulesValue)Commander, Detail(deferred, "commander_designation_id"));
        return deferred;
    }
}
