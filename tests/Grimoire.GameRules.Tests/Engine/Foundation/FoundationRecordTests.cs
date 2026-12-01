using System.Reflection;
using System.Text;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Scenarios;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Tests.Engine.Foundation;

/// <summary>The format, the contract identifiers, the code sets, canonical names, and the state hash memo.</summary>
public sealed class FoundationRecordTests
{
    [Fact]
    [Rule("903.5a")]
    [Rule("903.7")]
    public void CommanderFormatHasTheCommanderKeyAndNumbers()
    {
        var format = Format.Commander;

        Assert.Equal(4, format.PlayerCount);
        Assert.Equal(40, format.StartingLife);
        Assert.Equal(100, format.DeckSize);
        Assert.Equal("commander", format.Name);
        Assert.Equal(format, Format.FromName("commander"));
        Assert.Null(Format.FromName("Commander"));
    }

    [Fact]
    [LibraryContract]
    public void ContractNamesTheHashEngineShuffleAndSchemaVersions()
    {
        Assert.Equal("canonical-json-sha256-v1", RulesContract.HashFormat);
        Assert.Equal("rules-engine-3", RulesContract.EngineVersion);
        Assert.Equal("sha256-rank-v1", RulesContract.ShuffleAlgorithm);
        Assert.Equal("capability-schema-1", RulesContract.CapabilitySchemaVersion);
    }

    [Fact]
    [LibraryContract]
    public void CodeSetsAreOrdinalSnakeCaseAndMatchTheirConstants()
    {
        foreach (var (type, all) in new[]
                 {
                     (typeof(RulesErrorCodes), RulesErrorCodes.All),
                     (typeof(DeferredEffectReasons), DeferredEffectReasons.All),
                     (typeof(CapabilitySchemaErrorCodes), CapabilitySchemaErrorCodes.All),
                     (typeof(CapabilityUnsupportedReasons), CapabilityUnsupportedReasons.All),
                     (typeof(ScenarioErrorCodes), ScenarioErrorCodes.All),
                     (typeof(CompilationReasons), CompilationReasons.All),
                     (typeof(SupportTierReasons), SupportTierReasons.All),
                     (typeof(GameEventTypes), GameEventTypes.All),
                 })
        {
            Assert.NotEmpty(all);
            Assert.Same(StringComparer.Ordinal, all.KeyComparer);
            Assert.All(all, code => Assert.Matches("^[a-z][a-z0-9]*(_[a-z0-9]+)*$", code));
            var constants = type.GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(static field => field.IsLiteral)
                .Select(static field => (string)field.GetRawConstantValue()!)
                .Order(StringComparer.Ordinal);
            Assert.Equal(all.ToArray(), constants);
        }
    }

    [Fact]
    [LibraryContract]
    public void TheEventTypeCatalogHoldsTheInventoriedTypes() =>
        Assert.Equal(
            [
                "activated_ability_activated", "attackers_declared", "blockers_declared", "capability_effect_applied",
                "capability_effect_deferred", "card_drawn", "card_revealed", "combat_begun", "combat_damage_assigned",
                "combat_damage_dealt", "commander_cast_recorded", "commander_tax_increased", "commander_zone_chosen",
                "damage_dealt", "draw_effect_failed", "empty_library_draw", "game_started", "land_played", "life_gained", "life_lost",
                "life_paid", "mana_ability_activated", "mana_ability_effect_applied", "mulligan_declared", "mulligan_taken",
                "object_attached", "object_detached", "object_zone_changed", "opening_hand_bottomed", "opening_hand_kept", "permanents_untapped",
                "priority_passed", "priority_round_completed", "spell_cast", "stack_item_resolved",
                "state_based_action_applied", "state_based_actions_checked", "triggered_ability_put_on_stack",
                "turn_step_advanced",
            ],
            GameEventTypes.All);

    [Fact]
    [LibraryContract]
    public void EveryEnumValueHasAUniqueSnakeCaseName()
    {
        string[][] names =
        [
            [.. Enum.GetValues<Zone>().Select(CanonicalNames.Of)],
            [.. Enum.GetValues<GameStatus>().Select(CanonicalNames.Of)],
            [.. Enum.GetValues<TurnPhase>().Select(CanonicalNames.Of)],
            [.. Enum.GetValues<TurnStep>().Select(CanonicalNames.Of)],
            [.. Enum.GetValues<SetupPhase>().Select(CanonicalNames.Of)],
            [.. Enum.GetValues<MulliganDeclaration>().Select(CanonicalNames.Of)],
            [.. Enum.GetValues<CombatPhase>().Select(CanonicalNames.Of)],
            [.. Enum.GetValues<StackItemType>().Select(CanonicalNames.Of)],
            [.. Enum.GetValues<TargetType>().Select(CanonicalNames.Of)],
            [.. Enum.GetValues<TargetRequirementType>().Select(CanonicalNames.Of)],
            [.. Enum.GetValues<InputVisibility>().Select(CanonicalNames.Of)],
            [.. Enum.GetValues<ManaColor>().Select(CanonicalNames.Of)],
            [.. Enum.GetValues<SupportStatus>().Select(CanonicalNames.Of)],
            [.. Enum.GetValues<EventCauseKind>().Select(CanonicalNames.Of)],
            [.. Enum.GetValues<ZoneChangeReason>().Select(CanonicalNames.Of)],
            [.. Enum.GetValues<InteractionCategory>().Select(CanonicalNames.Of)],
            [.. Enum.GetValues<InteractionSubject>().Select(CanonicalNames.Of)],
        ];

        foreach (var set in names)
        {
            Assert.NotEmpty(set);
            Assert.All(set, static name => Assert.Matches("^[a-z]+(_[a-z]+)*$", name));
            Assert.Equal(set.Length, set.Distinct(StringComparer.Ordinal).Count());
        }

        Assert.Equal("precombat_main", CanonicalNames.Of(TurnStep.PrecombatMain));
        Assert.Equal("object", CanonicalNames.Of(TargetType.GameObject));
    }

    [Fact]
    [LibraryContract]
    public void StateHashIsMemoizedPerInstanceAndRecomputedForACopy()
    {
        var state = State();
        var hash = state.StateHash;

        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.Same(hash, state.StateHash);
        Assert.Equal(hash, State().StateHash);

        var changed = state with { Seed = "other" };
        Assert.NotEqual(hash, changed.StateHash);
        Assert.Equal((State() with { Seed = "other" }).StateHash, changed.StateHash);

        var copy = state with { };
        Assert.Equal(state, copy);
        Assert.Equal(hash, copy.StateHash);
    }

    [Fact]
    [LibraryContract]
    public void StateHashLeavesOutTheBundleAndSeatsButCoversTheEventChain()
    {
        var state = State();

        Assert.Equal(state.StateHash, (state with { Seats = [new Seat { PlayerId = "p1" }] }).StateHash);
        Assert.Equal(state.StateHash, (state with { SnapshotBundle = new SnapshotBundle { Catalog = new CatalogManifest { Version = "c" } } }).StateHash);
        Assert.NotEqual(state.StateHash, (state with { SnapshotDigest = new string('1', 64) }).StateHash);
        Assert.NotEqual(state.StateHash, state.AppendEvent(GameEventTypes.PriorityPassed, "p1", null, null, RulesValue.EmptyMap, EventCause.PlayerAction("p1", null)).StateHash);
    }

    [Fact]
    [LibraryContract]
    public void StateHashCoversPriorityPassOrder()
    {
        var state = State();
        var forward = state with { PriorityPassPlayerIds = ["p1", "p2"] };
        var reversed = state with { PriorityPassPlayerIds = ["p2", "p1"] };

        Assert.NotEqual(state.StateHash, forward.StateHash);
        Assert.NotEqual(forward.StateHash, reversed.StateHash);
    }

    [Fact]
    [LibraryContract]
    public void StateWritesItsHeadFieldsInDeclaredOrder()
    {
        var text = Encoding.UTF8.GetString(CanonicalWriter.BytesOf(State()));

        Assert.StartsWith(
            $"{{\"snapshotDigest\":\"{new string('0', 64)}\",\"format\":{{\"name\":\"commander\",\"playerCount\":4,\"startingLife\":40,\"deckSize\":100}},\"seed\":\"7\",\"status\":\"waiting\",",
            text);
        Assert.Contains(",\"priorityPlayerId\":null,\"priorityPassPlayerIds\":[],\"stack\":[],", text, StringComparison.Ordinal);
        Assert.EndsWith($",\"eventCount\":0,\"eventChain\":\"{new string('0', 64)}\"}}", text);
    }

    /// <summary>
    /// Guards the hand-written copy constructor behind <c>with</c>: every settable property must
    /// be populated with a non-default value here and survive the copy.
    /// </summary>
    [Fact]
    [LibraryContract]
    public void CopyKeepsEveryStateProperty()
    {
        var populated = new GameState
        {
            SnapshotBundle = new SnapshotBundle { Catalog = new CatalogManifest { Version = "catalog-1" } },
            SnapshotDigest = new string('1', 64),
            Format = Format.Commander with { Name = "custom" },
            Seats = [new Seat { PlayerId = "p1" }],
            Seed = "seed",
            Status = GameStatus.Finished,
            Turn = new TurnState { Number = 3 },
            ActivePlayerId = "p1",
            Players = SortedKeyed.From([KeyValuePair.Create("p1", new PlayerState { Id = "p1" })]),
            TurnOrder = ["p1"],
            PriorityPlayerId = "p1",
            PriorityPassPlayerIds = ["p1"],
            Stack = [new StackItem { Id = "s1" }],
            ManaPools = SortedKeyed.From([KeyValuePair.Create("p1", new ManaPool())]),
            LandPlays = SortedKeyed.From([KeyValuePair.Create("p1", 1L)]),
            Setup = new SetupState { OpeningHandSize = 7 },
            Combat = new CombatState { Phase = CombatPhase.Complete },
            Commander = new CommanderState { Tax = SortedKeyed.From([KeyValuePair.Create("c1", 2L)]) },
            Events = [GameEvent.Create(0, GameEventTypes.CardDrawn, "p1", null, null, RulesValue.EmptyMap, EventCause.TurnRule(null, null))],
            EventChain = new string('2', 64),
        };
        var blank = new GameState();
        var copy = populated with { };

        var properties = typeof(GameState).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(static property => property.SetMethod is not null)
            .ToArray();
        Assert.NotEmpty(properties);
        Assert.All(properties, property =>
        {
            var value = property.GetValue(populated);
            Assert.False(Equals(value, property.GetValue(blank)), $"{property.Name} is not populated by this test.");
            Assert.True(Equals(value, property.GetValue(copy)), $"{property.Name} is not kept by the copy constructor.");
        });
    }

    private static GameState State() => new()
    {
        SnapshotDigest = new string('0', 64),
        Seed = "7",
        TurnOrder = ["p1", "p2"],
    };
}
