using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Resolution.ResolutionTestGames;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Resolution;

/// <summary>Attaching, detaching, invalid-attachment state-based actions, and attached modifiers.</summary>
public sealed class AttachmentTests
{
    private static readonly ObjectCharacteristics PlainAttachment = TestCards.Attachment();

    private static GameState Started(string seed, ImmutableArray<Seat>? seats = null) =>
        TestGames.CompleteSetup(TestGames.New(seed, seats));

    [Fact]
    [Rule("701.3a")]
    [Rule("701.3d")]
    public void AttachAndDetachAreDeterministicAndPublicOnBattlefieldObjects()
    {
        var game = Started("seed-attachment");
        game = WithBattlefield(game, "p1", Card("test-aura", PlainAttachment));
        game = WithBattlefield(game, "p2", Card("host-creature", Creature(2, 2)));

        var attached = AssertSuccess(game.AttachObject("p1", "p1:battlefield:0", "p2:battlefield:0", EventCause.PlayerAction("p1", null)));

        Assert.Equal("p2:battlefield:0", Battlefield(attached, "p1", "p1:battlefield:0").AttachedToId);
        var publicView = RulesEngine.View(attached, Viewer.Public);
        Assert.Equal("p2:battlefield:0", publicView.Players["p1"].Zones.Battlefield[0].Card.AttachedToId);
        var attachedEvent = Assert.Single(Events(attached, GameEventTypes.ObjectAttached));
        Assert.Equal("p1:battlefield:0", attachedEvent.ObjectId);
        Assert.Equal((RulesValue)"p2:battlefield:0", Detail(attachedEvent, "attached_to_id"));

        var detached = AssertSuccess(attached.DetachObject("p1", "p1:battlefield:0", EventCause.PlayerAction("p1", null)));

        Assert.Null(Battlefield(detached, "p1", "p1:battlefield:0").AttachedToId);
        var detachedEvent = Assert.Single(Events(detached, GameEventTypes.ObjectDetached));
        Assert.Equal("p1:battlefield:0", detachedEvent.ObjectId);
        Assert.Equal((RulesValue)"manual", Detail(detachedEvent, "reason"));
        Assert.Equal((RulesValue)"p2:battlefield:0", Detail(detachedEvent, "attached_to_id"));
        AssertFails(RulesErrorCodes.AttachmentNotAttached, detached.DetachObject("p1", "p1:battlefield:0", EventCause.PlayerAction("p1", null)));
    }

    [Fact]
    [Rule("400.7")]
    [Rule("704.5g")]
    public void AttachmentRelationsAreClearedOutsideTheBattlefield()
    {
        var library = TestCards.Cards("blank", "blank", "blank", "blank", "blank", "blank", "blank")
            .Add(TestCards.Card("stale-library-aura") with { AttachedToId = "p2:battlefield:0" });
        var game = TestGames.New("seed-attachment-zone", [Seat("p1", library), Seat("p2"), Seat("p3"), Seat("p4")]);

        Assert.All(game.Players["p1"].Zones.Hand, static card => Assert.Null(card.AttachedToId));
        Assert.All(game.Players["p1"].Zones.Library, static card => Assert.Null(card.AttachedToId));

        // An attached creature attachment that dies loses its attachment on the way to the graveyard.
        game = WithBattlefield(
            TestGames.CompleteSetup(game),
            "p1",
            Card("animated-aura", TestCards.Creature(1, 1) with { IsAttachment = true, AttachmentHost = "creature" }, attachedToId: "p1:battlefield:1"),
            Card("host-creature", Creature(2, 2)));
        game = EditBattlefield(game, "p1", "p1:battlefield:0", static card => card with { Damage = 1 });

        var checkedGame = game.CheckStateBasedActions();

        var dead = Assert.Single(checkedGame.Players["p1"].Zones.Graveyard, static card => card.CardId == "animated-aura");
        Assert.Equal(Zone.Graveyard, dead.Zone);
        Assert.Null(dead.AttachedToId);
    }

    [Fact]
    [Rule("701.3a")]
    public void PermanentAttachmentHostsAcceptLands()
    {
        var game = Started("seed-permanent-attachment");
        game = WithBattlefield(game, "p1", Card("test-fortification", new ObjectCharacteristics { IsAttachment = true, AttachmentHost = "permanent" }));
        game = WithBattlefield(game, "p2", Card("test-land", TestCards.Land()));

        var attached = AssertSuccess(game.AttachObject("p1", "p1:battlefield:0", "p2:battlefield:0", EventCause.PlayerAction("p1", null)));

        Assert.Equal("p2:battlefield:0", Battlefield(attached, "p1", "p1:battlefield:0").AttachedToId);
    }

    [Fact]
    [Rule("701.3b")]
    public void AttachRejectsHiddenIllegalUnmarkedAndSelfAttachments()
    {
        var game = Started("seed-attachment-invalid");
        game = WithBattlefield(
            game,
            "p1",
            Card("not-attachment", new ObjectCharacteristics()),
            Card("test-aura", PlainAttachment),
            Card("artifact-host", Typed("Artifact")),
            Card("odd-attachment", new ObjectCharacteristics { IsAttachment = true, AttachmentHost = "player" }));
        game = WithHand(game, "p1", Card("hidden-host", Creature(2, 2)));

        AssertFails(RulesErrorCodes.ObjectNotAttachment, game.AttachObject("p1", "p1:battlefield:0", "p1:battlefield:2", EventCause.PlayerAction("p1", null)));
        AssertFails(RulesErrorCodes.AttachmentSelfReference, game.AttachObject("p1", "p1:battlefield:1", "p1:battlefield:1", EventCause.PlayerAction("p1", null)));
        AssertFails(RulesErrorCodes.AttachmentHostNotFound, game.AttachObject("p1", "p1:battlefield:1", "p1:hand:0", EventCause.PlayerAction("p1", null)));
        AssertFails(RulesErrorCodes.IllegalAttachmentHost, game.AttachObject("p1", "p1:battlefield:1", "p1:battlefield:2", EventCause.PlayerAction("p1", null)));
        AssertFails(RulesErrorCodes.UnsupportedAttachmentHost, game.AttachObject("p1", "p1:battlefield:3", "p1:battlefield:2", EventCause.PlayerAction("p1", null)));
        AssertFails(RulesErrorCodes.ObjectNotOnBattlefield, game.AttachObject("p2", "p1:battlefield:1", "p1:battlefield:2", EventCause.PlayerAction("p2", null)));
        AssertFails(RulesErrorCodes.UnknownPlayer, game.AttachObject("p9", "p1:battlefield:1", "p1:battlefield:2", EventCause.PlayerAction("p9", null)));
        var lost = WithPlayer(game, "p1", static player => player with { HasLost = true });
        AssertFails(RulesErrorCodes.PlayerLost, lost.AttachObject("p1", "p1:battlefield:1", "p1:battlefield:2", EventCause.PlayerAction("p1", null)));
    }

    [Fact]
    [Rule("704.5g")]
    [Rule("704.5n")]
    public void StateBasedActionsDetachAttachmentsWhoseHostsLeave()
    {
        var game = Started("seed-attachment-sba");
        game = WithBattlefield(game, "p1", Card("test-aura", PlainAttachment, attachedToId: "p1:battlefield:1"), Card("host-creature", Creature(2, 2)));
        game = EditBattlefield(game, "p1", "p1:battlefield:1", static card => card with { Damage = 2 });

        var checkedGame = game.CheckStateBasedActions();

        var aura = Assert.Single(checkedGame.Players["p1"].Zones.Battlefield);
        Assert.Equal("test-aura", aura.CardId);
        Assert.Null(aura.AttachedToId);
        Assert.Equal(["host-creature"], CardIds(checkedGame.Players["p1"].Zones.Graveyard));
        var action = Assert.Single(AttachmentActions(checkedGame));
        Assert.Equal("p1", action.PlayerId);
        Assert.Equal("p1:battlefield:0", action.ObjectId);
        Assert.Equal(Zone.Battlefield, action.Zone);
        Assert.Equal((RulesValue)"attachment_detached", Detail(action, "action"));
        Assert.Equal((RulesValue)"test-aura", Detail(action, "card_id"));
        Assert.Equal((RulesValue)"p1:battlefield:1", Detail(action, "attached_to_id"));
        Assert.Equal((RulesValue)"missing_attachment_host", Detail(action, "reason"));

        var check = Assert.Single(Events(checkedGame, GameEventTypes.StateBasedActionsChecked));
        var recorded = Assert.IsType<RulesMap>(Assert.Single(Assert.IsType<RulesList>(Detail(check, "attachment_actions")).Items));
        Assert.Equal((RulesValue)"battlefield", recorded.Entries["destination"]);
        Assert.Equal((RulesValue)"p1", recorded.Entries["player_id"]);
    }

    [Fact]
    [Rule("704.5a")]
    [Rule("800.4a")]
    [Rule("704.5n")]
    public void StateBasedActionsDetachSurvivingAttachmentsAfterAPlayerLossRemovesTheirHosts()
    {
        var game = Started("seed-attachment-loss");
        game = WithBattlefield(game, "p1", Card("test-aura", PlainAttachment, attachedToId: "p2:battlefield:0"));
        game = WithBattlefield(game, "p2", Card("host-creature", Creature(2, 2)));
        game = WithPlayer(game, "p2", static player => player with { Life = 0 });

        var checkedGame = game.CheckStateBasedActions();

        Assert.True(checkedGame.Players["p2"].HasLost);
        Assert.Empty(checkedGame.Players["p2"].Zones.Battlefield);
        Assert.Null(Assert.Single(checkedGame.Players["p1"].Zones.Battlefield).AttachedToId);
        var action = Assert.Single(AttachmentActions(checkedGame));
        Assert.Equal("p1:battlefield:0", action.ObjectId);
        Assert.Equal((RulesValue)"p2:battlefield:0", Detail(action, "attached_to_id"));
        Assert.Equal((RulesValue)"missing_attachment_host", Detail(action, "reason"));
    }

    [Fact]
    [Rule("704.5g")]
    [Rule("704.5m")]
    public void StateBasedActionsPutAurasIntoTheGraveyardWhenTheirHostsLeave()
    {
        var game = Started("seed-aura-sba-cleanup");
        game = WithBattlefield(game, "p1", Card("test-aura", Aura(), attachedToId: "p2:battlefield:0"));
        game = WithBattlefield(game, "p2", Card("host-creature", Creature(2, 2)));
        game = EditBattlefield(game, "p2", "p2:battlefield:0", static card => card with { Damage = 2 });

        var checkedGame = game.CheckStateBasedActions();

        Assert.Empty(checkedGame.Players["p1"].Zones.Battlefield);
        var aura = Assert.Single(checkedGame.Players["p1"].Zones.Graveyard);
        Assert.Equal(("test-aura", Zone.Graveyard), (aura.CardId, aura.Zone));
        Assert.Null(aura.AttachedToId);
        Assert.Equal(["host-creature"], CardIds(checkedGame.Players["p2"].Zones.Graveyard));
        var action = Assert.Single(AttachmentActions(checkedGame));
        Assert.Equal(Zone.Graveyard, action.Zone);
        Assert.Equal((RulesValue)"attachment_put_into_graveyard", Detail(action, "action"));
        Assert.Equal((RulesValue)"p2:battlefield:0", Detail(action, "attached_to_id"));
        Assert.Equal((RulesValue)"missing_attachment_host", Detail(action, "reason"));
    }

    [Fact]
    [Rule("704.5m")]
    public void AnAuraPutIntoTheGraveyardRecordsAnInvalidAttachmentMove()
    {
        var game = Started("seed-zone-invalid-attachment");
        game = WithBattlefield(game, "p1", Card("test-aura", Aura(), attachedToId: "p2:battlefield:0"));
        game = WithBattlefield(game, "p2", Card("host-creature", Creature(2, 2)));
        game = EditBattlefield(game, "p2", "p2:battlefield:0", static card => card with { Damage = 2 });
        var before = game;

        game = game.CheckStateBasedActions();

        var aura = EventAssert.ZoneChangeOf(game, "p1:battlefield:0", before.Events.Count);
        EventAssert.ZoneChanged(aura, "p1:battlefield:0", "test-aura", "p1", "p1", Zone.Battlefield, Zone.Graveyard, ZoneChangeReason.InvalidAttachment);
        Assert.Null(CauseAssert.StateBased(aura.Cause));
        Assert.True(aura.Index < Assert.Single(AttachmentActions(game)).Index);
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("704.5m")]
    [Rule("704.5n")]
    [Rule("704.5p")]
    public void StateBasedActionsPutUnattachedAurasIntoTheGraveyardAndCleanUpUnmodeledAttachments()
    {
        var game = Started("seed-unattached-aura");
        game = WithBattlefield(
            game,
            "p1",
            Card("loose-aura", Aura()),
            Card("loose-equipment", PlainAttachment),
            Card("not-an-attachment", Creature(1, 1), attachedToId: "p1:battlefield:3"),
            Card("host", Creature(2, 2)),
            Card("self-attached", PlainAttachment, attachedToId: "p1:battlefield:4"));

        var checkedGame = game.CheckStateBasedActions();

        Assert.Equal(["loose-aura"], CardIds(checkedGame.Players["p1"].Zones.Graveyard));
        Assert.All(checkedGame.Players["p1"].Zones.Battlefield, static card => Assert.Null(card.AttachedToId));
        Assert.Equal(
            ["unattached_aura", "unmodeled_attachment_state", "attachment_self_reference"],
            AttachmentActions(checkedGame).Select(static action => ((RulesText)Detail(action, "reason")).Value));
    }

    [Fact]
    [Rule("701.8a")]
    [Rule("704.5n")]
    [Rule("117.5")]
    public void DestroySpellResolutionAppliesAttachmentCleanupBeforePriorityResumes()
    {
        var game = MainPhase("seed-attachment-destroy-sba", Seats(Copies("blank", 8)));
        game = WithHand(game, "p1", Card("murder", SpellWith("Sorcery", new DestroyEffect("creature")), name: "Murder"));
        game = WithBattlefield(game, "p2", Card("test-aura", PlainAttachment, attachedToId: "p2:battlefield:1"), Card("host-creature", Creature(2, 2)));

        game = CastAndResolve(game, "p1:hand:0", ObjectTarget("p2:battlefield:1"));

        var aura = Assert.Single(game.Players["p2"].Zones.Battlefield);
        Assert.Equal("test-aura", aura.CardId);
        Assert.Null(aura.AttachedToId);
        Assert.Contains(game.Players["p2"].Zones.Graveyard, static card => card.CardId == "host-creature");
        var action = Assert.Single(AttachmentActions(game));
        Assert.Equal("p2:battlefield:0", action.ObjectId);
        Assert.Equal((RulesValue)"p2:battlefield:1", Detail(action, "attached_to_id"));
        Assert.Equal("p1", game.PriorityPlayerId);
    }

    [Fact]
    [Rule("613.1f")]
    [Rule("613.4c")]
    public void AttachedModifiersDeriveTheHostsPublicCharacteristicsWithoutChangingItsState()
    {
        var game = Started("seed-attached-modifier-view");
        game = WithBattlefield(game, "p1", Card("test-aura", TestCards.Attachment(TestCards.HostPowerToughness(2, 2), TestCards.HostKeywords("flying"))));
        game = WithBattlefield(game, "p2", Card("host-creature", Creature(2, 3)));

        var attached = AssertSuccess(game.AttachObject("p1", "p1:battlefield:0", "p2:battlefield:0", EventCause.PlayerAction("p1", null)));

        var host = Battlefield(attached, "p2", "p2:battlefield:0");
        Assert.Equal((2L, 3L), (host.Characteristics.Power, host.Characteristics.Toughness));
        var view = Assert.Single(RulesEngine.View(attached, Viewer.Public).Players["p2"].Zones.Battlefield);
        Assert.Equal((4L, 5L), (view.Power, view.Toughness));
        Assert.Equal(["flying"], view.Keywords);
        Assert.True(view.IsModified);

        var detached = AssertSuccess(attached.DetachObject("p1", "p1:battlefield:0", EventCause.PlayerAction("p1", null)));
        var detachedView = Assert.Single(RulesEngine.View(detached, Viewer.Public).Players["p2"].Zones.Battlefield);
        Assert.Equal((2L, 3L), (detachedView.Power, detachedView.Toughness));
        Assert.Empty(detachedView.Keywords);
        Assert.False(detachedView.IsModified);
    }

    [Fact]
    [LibraryContract]
    public void PublicViewsKeepUnmodifiedCreatures()
    {
        var game = Started("seed-unmodified-view");
        game = WithBattlefield(game, "p1", Card("unmodified-creature", Creature(2, 3, "mystery")));

        var view = Assert.Single(RulesEngine.View(game, Viewer.Public).Players["p1"].Zones.Battlefield);

        Assert.Equal((2L, 3L), (view.Power, view.Toughness));
        Assert.Equal(["mystery"], view.Keywords);
        Assert.False(view.IsModified);
    }

    [Fact]
    [LibraryContract]
    public void ModifiersOutsideTheModeledShapeAreIgnoredSafely()
    {
        // The old malformed shapes (missing deltas, an unknown condition) are unrepresentable; the
        // typed stand-ins are modifiers that apply to something other than the attached host or are
        // not static.
        var game = Started("seed-malformed-modifier");
        game = WithBattlefield(
            game,
            "p1",
            Card("malformed-aura", TestCards.Attachment(
                new PowerToughnessModifierEffect("controller", "static", 2, 2),
                new KeywordModifierEffect("attached_host", "while_tapped", ["flying"]))),
            Card("host-creature", Creature(2, 2)));

        game = AssertSuccess(game.AttachObject("p1", "p1:battlefield:0", "p1:battlefield:1", EventCause.PlayerAction("p1", null)));

        var host = RulesEngine.View(game, Viewer.Public).Players["p1"].Zones.Battlefield[1];
        Assert.Equal((2L, 2L), (host.Power, host.Toughness));
        Assert.Empty(host.Keywords);
        var checkedGame = game.CheckStateBasedActions();
        Assert.Equal(["malformed-aura", "host-creature"], CardIds(checkedGame.Players["p1"].Zones.Battlefield));
    }

    [Fact]
    [Rule("510.1a")]
    [Rule("510.1b")]
    [Rule("613.4c")]
    public void CombatDamageUsesAttachedPowerModifiers()
    {
        var game = Started("seed-attached-power");
        game = WithBattlefield(game, "p1", Card("test-equipment", TestCards.Attachment(TestCards.HostPowerToughness(2, 0))), Card("modified-attacker", Creature(2, 2)));
        game = AssertSuccess(game.AttachObject("p1", "p1:battlefield:0", "p1:battlefield:1", EventCause.PlayerAction("p1", null)));

        game = AssertSuccess(game.BeginCombat());
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:1", "p2"))));
        game = AssertSuccess(game.DeclareBlockers("p2", Blocks()));
        game = AssertSuccess(game.AssignCombatDamage());

        Assert.Equal(36, game.Players["p2"].Life);
    }

    [Fact]
    [Rule("702.9b")]
    [Rule("702.17b")]
    [Rule("613.1f")]
    public void AttachedKeywordModifiersAffectCombatLegality()
    {
        var game = Started("seed-attached-keyword");
        game = WithBattlefield(game, "p1", Card("flying-attacker", Creature(2, 2, "flying")));
        game = WithBattlefield(game, "p2", Card("test-aura", TestCards.Attachment(TestCards.HostKeywords("reach"))), Card("modified-blocker", Creature(2, 2)));
        game = AssertSuccess(game.BeginCombat());
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:0", "p2"))));

        AssertFails(RulesErrorCodes.BlockerLacksFlyingOrReach, game.DeclareBlockers("p2", Blocks(("p2:battlefield:1", "p1:battlefield:0"))));

        game = AssertSuccess(game.AttachObject("p2", "p2:battlefield:0", "p2:battlefield:1", EventCause.PlayerAction("p2", null)));
        AssertSuccess(game.DeclareBlockers("p2", Blocks(("p2:battlefield:1", "p1:battlefield:0"))));
    }

    [Fact]
    [Rule("704.5f")]
    [Rule("704.5n")]
    [Rule("613.4c")]
    public void StateBasedActionsUseAttachedToughnessModifiers()
    {
        var game = Started("seed-attached-zero-toughness");
        game = WithBattlefield(game, "p1", Card("test-curse", TestCards.Attachment(TestCards.HostPowerToughness(0, -2))), Card("host-creature", Creature(2, 2)));
        game = AssertSuccess(game.AttachObject("p1", "p1:battlefield:0", "p1:battlefield:1", EventCause.PlayerAction("p1", null)));

        var checkedGame = game.CheckStateBasedActions();

        var curse = Assert.Single(checkedGame.Players["p1"].Zones.Battlefield);
        Assert.Equal("test-curse", curse.CardId);
        Assert.Null(curse.AttachedToId);
        Assert.Contains(checkedGame.Players["p1"].Zones.Graveyard, static card => card.CardId == "host-creature");
        Assert.Contains(
            Events(checkedGame, GameEventTypes.StateBasedActionApplied),
            static gameEvent => gameEvent.ObjectId == "p1:battlefield:1" && Detail(gameEvent, "action") == (RulesValue)"creature_zero_toughness");
        var action = Assert.Single(AttachmentActions(checkedGame));
        Assert.Equal("p1:battlefield:0", action.ObjectId);
        Assert.Equal((RulesValue)"missing_attachment_host", Detail(action, "reason"));
    }
}
