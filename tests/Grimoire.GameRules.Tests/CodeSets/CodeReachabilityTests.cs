using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Capabilities.Providers;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Capabilities;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Mana.ManaTestGames;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;
using Resolution = Grimoire.GameRules.Tests.Engine.Resolution.ResolutionTestGames;

namespace Grimoire.GameRules.Tests.CodeSets;

/// <summary>
/// Produces the codes no behavior test asserts by its constant, so each member of each set has a
/// test that reaches it.
/// </summary>
public sealed class CodeReachabilityTests
{
    [Fact]
    public void APlayerWhoHasDeclaredAMulliganCannotDeclareAgainThisRound()
    {
        var game = TestGames.ApplyAll(TestGames.New("seed-codes-mulligan"), TestGames.Action("mulligan", "p1", "mulligan"));

        AssertFails(RulesErrorCodes.MulliganAlreadyDeclared, RulesEngine.ApplyAction(game, TestGames.Action("mulligan", "p1", "mulligan")));
    }

    [Fact]
    public void SetupActionsFailOnceSetupHasClosed()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-codes-setup-closed"));

        AssertFails(RulesErrorCodes.SetupPhaseClosed, RulesEngine.ApplyAction(game, TestGames.Action("keep_hand", "p1", "keep_hand")));
    }

    [Fact]
    public void OnlyALandCanBePlayedAsALand()
    {
        var game = TestGames.WithZone(MainPhase(seed: "seed-codes-not-land"), "p1", Zone.Hand, TestCards.Card("test-spell", "Test Spell", Spell("{1}", "Sorcery")));

        AssertFails(RulesErrorCodes.NotLand, PlayLand(game, "p1", "p1:hand:0"));
    }

    [Fact]
    public void ALandOrAnUncastableCardCannotBeCast()
    {
        var game = TestGames.WithZone(
            MainPhase(seed: "seed-codes-uncastable"),
            "p1",
            Zone.Hand,
            TestCards.Card("test-land", "Test Land", TestCards.Land()),
            TestCards.Card("test-scheme", "Test Scheme", new ObjectCharacteristics { CardTypes = ["Sorcery"], ManaCost = "{1}" }));

        AssertFails(RulesErrorCodes.NotCastableLand, Cast(game, "p1", "p1:hand:0", "hand"));
        AssertFails(RulesErrorCodes.UnsupportedCast, Cast(game, "p1", "p1:hand:1", "hand"));
    }

    [Fact]
    public void TheCommandZoneCastsOnlyTheCastersOwnDesignatedCommander()
    {
        var spell = Spell("{1}", "Creature");
        var game = TestGames.WithZone(
            MainPhase(seed: "seed-codes-command-zone"),
            "p1",
            Zone.Command,
            TestCards.Card("borrowed", "Borrowed Card", spell) with { CommanderDesignationId = "p2:commander:0" },
            TestCards.Card("undesignated", "Undesignated Card", spell));
        game = EditZone(game, "p1", Zone.Command, static card => card.CardId == "borrowed" ? card with { OwnerId = "p2" } : card);

        AssertFails(RulesErrorCodes.NotCommanderOwner, Cast(game, "p1", "p1:command:0", "command"));
        AssertFails(RulesErrorCodes.NotCommander, Cast(game, "p1", "p1:command:1", "command"));
    }

    [Fact]
    public void AnXDrawWithoutAnXValueDefersInsteadOfDrawing()
    {
        var game = Resolution.WithHand(
            Resolution.MainPhase("seed-codes-x-missing", Resolution.Seats(Resolution.Copies("blank", 6))),
            "p1",
            Resolution.Card("x-draw", Resolution.SpellWith("Sorcery", new DrawCardsEffect(0, true, "controller", null))));

        game = Resolution.CastAndResolve(game, "p1:hand:0");

        var deferred = Assert.Single(Resolution.Deferred(game, "draw_cards"));
        Assert.Equal((RulesValue)DeferredEffectReasons.XValueMissing, Resolution.Detail(deferred, "reason"));
    }

    [Fact]
    public void ASearchWhoseControllerIsGoneDefers()
    {
        var search = new SearchLibraryToBattlefieldEffect(new SearchSelector("land_subtype", ["Forest"]), false, true, null);
        var game = Resolution.WithHand(
            Resolution.MainPhase("seed-codes-player-missing", Resolution.Seats(Resolution.Copies("blank", 6))),
            "p1",
            Resolution.Card("search", Resolution.SpellWith("Sorcery", search)));
        game = Resolution.Cast(game, "p1", "p1:hand:0");

        // No action removes a player from the game; a state edit stands in for a stack item whose controller is unknown.
        game = TestGames.PassPriorityRound(game with { Stack = [game.Stack[0] with { ControllerId = "p9" }] });

        var deferred = Assert.Single(Resolution.Deferred(game, "search_library_to_battlefield"));
        Assert.Equal((RulesValue)DeferredEffectReasons.PlayerMissing, Resolution.Detail(deferred, "reason"));
    }

    [Fact]
    public void ASupportedCapabilityThatFailsTheSchemaIsDowngraded()
    {
        var invalid = CapabilityTestSupport.Supported("bad-removal", effects: [new DestroyEffect("nonblack_creature")]);

        var capability = CapabilityTestSupport.FromCapabilities(invalid).CardsByOracleId["bad-removal"];

        Assert.Equal(SupportStatus.Unsupported, capability.SupportStatus);
        Assert.Equal([CapabilityUnsupportedReasons.InvalidCapabilitySchema], capability.UnsupportedReasons);
    }

    [Fact]
    public void TwoProviderClaimsOrAClaimForAnotherCardStayUnsupported()
    {
        static CardCapability Claim(CatalogCardSnapshot snapshot, string oracleCardId) => CapabilityTestSupport.Supported(oracleCardId) with
        {
            Name = snapshot.Name,
            Effects = [new DrawCardsEffect(1, false, "controller", null)],
        };

        ImmutableArray<ICapabilityProvider> providers =
        [
            new CapabilityTestSupport.FixedProvider("Contested", static snapshot => Claim(snapshot, snapshot.OracleCardId)),
            new CapabilityTestSupport.FixedProvider("Contested", static snapshot => Claim(snapshot, snapshot.OracleCardId)),
            new CapabilityTestSupport.FixedProvider("Misfiled", static snapshot => Claim(snapshot, "another-card")),
        ];

        var bundle = CapabilityTestSupport.BuildWith(
            providers,
            CapabilityTestSupport.Snapshot("contested", "Contested"),
            CapabilityTestSupport.Snapshot("misfiled", "Misfiled"));

        Assert.Equal([CapabilityUnsupportedReasons.CapabilityProviderConflict], bundle.CardsByOracleId["contested"].UnsupportedReasons);
        Assert.Equal([CapabilityUnsupportedReasons.CapabilityProviderIdentityMismatch], bundle.CardsByOracleId["misfiled"].UnsupportedReasons);
    }

    [Fact]
    public void SnapshotsWithoutATypeLineOrWithAnUnknownBasicLandAreUnsupported()
    {
        var untyped = CardSnapshotNormalizer.Normalize(new CatalogCardFacts { OracleCardId = "untyped", Name = "Untyped" });
        var unknownBasic = CardSnapshotNormalizer.Normalize(new CatalogCardFacts
        {
            OracleCardId = "lair",
            Name = "Lair",
            PayloadName = "Lair",
            PayloadTypeLine = "Basic Land — Lair",
        });

        Assert.Equal([CapabilityUnsupportedReasons.MissingTypeLine], untyped.UnsupportedReasons);
        Assert.Equal([CapabilityUnsupportedReasons.BasicLandManaUnknown], unknownBasic.UnsupportedReasons);
    }
}
