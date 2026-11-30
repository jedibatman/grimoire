using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Mana;

/// <summary>Mana, land, cast, and activation helpers: capability-derived cards, placed objects, and direct actions.</summary>
internal static class ManaTestGames
{
    /// <summary>A game with setup closed, empty hands and libraries, and p1 in the precombat main phase with priority.</summary>
    public static GameState MainPhase(SnapshotBundle? bundle = null, string seed = "seed-mana") =>
        AtStep(TestGames.CompleteSetup(TestGames.New(seed, TestGames.SeatsWithLibraries(), bundle)), TurnPhase.Main, TurnStep.PrecombatMain);

    /// <summary>
    /// Replaces one zone of a player with objects whose characteristics are derived from
    /// <paramref name="bundle"/> and merged with any the card supplies; ids are <c>{player}:{zone}:{index}</c>.
    /// </summary>
    public static GameState Place(GameState game, SnapshotBundle bundle, string playerId, Zone zone, params IEnumerable<SeatCard> cards)
    {
        var seats = TestGames.SeatsWithLibraries();
        var derived = TestGames.New("derive", seats.SetItem(0, seats[0] with { Battlefield = [.. cards] }), bundle).Players["p1"].Zones.Battlefield;
        var placed = TestGames.WithZone(game, playerId, zone, derived.Select(static card => TestCards.Card(card.CardId, card.Name)));
        var characteristics = derived.Select(static card => card.Characteristics).ToImmutableArray();
        var index = 0;
        return EditZone(placed, playerId, zone, card => card with { Characteristics = characteristics[index++] });
    }

    /// <summary>A catalog snapshot that no capability has been authored for yet, so a provider must claim it.</summary>
    public static CatalogCardSnapshot Snapshot(
        string name,
        string oracleText,
        string typeLine = "Land",
        ImmutableArray<string> cardTypes = default,
        ImmutableArray<string> subtypes = default,
        string? manaCost = null,
        ImmutableArray<string> keywords = default,
        string? power = null,
        string? toughness = null) => new()
        {
            OracleCardId = Slug(name),
            Name = name,
            Layout = "normal",
            OracleText = oracleText,
            FaceNames = [name],
            FaceOracleTexts = [oracleText],
            TypeLine = typeLine,
            CardTypes = cardTypes.IsDefault ? ["Land"] : cardTypes,
            Subtypes = subtypes.IsDefault ? [] : subtypes,
            ManaCosts = manaCost is null ? [] : [manaCost],
            Keywords = keywords.IsDefault ? [] : keywords,
            Power = power,
            Toughness = toughness,
            SupportStatus = SupportStatus.Unsupported,
            UnsupportedReasons = [CapabilityUnsupportedReasons.CapabilityNotAuthored],
        };

    /// <summary>The capability the default providers derive for <paramref name="snapshot"/>; asserts that it is supported.</summary>
    public static CardCapability Derived(CatalogCardSnapshot snapshot)
    {
        var bundle = CapabilityBundle.Build([snapshot], "capabilities-v1", true, DateTimeOffset.UnixEpoch);
        var capability = bundle.CardsByOracleId[snapshot.OracleCardId];
        Assert.True(capability.SupportStatus == SupportStatus.Supported, snapshot.Name + ": " + string.Join(',', capability.UnsupportedReasons));
        return capability;
    }

    /// <summary>A snapshot bundle of the capabilities the default providers derive for <paramref name="snapshots"/>.</summary>
    public static SnapshotBundle DerivedBundle(params IEnumerable<CatalogCardSnapshot> snapshots) => TestCards.Bundle(snapshots.Select(Derived));

    /// <summary>The five basic lands as capabilities, by their lowercase name.</summary>
    public static ImmutableArray<CardCapability> Basics =>
    [
        TestCards.BasicLandCapability("plains", "Plains", "W"),
        TestCards.BasicLandCapability("island", "Island", "U"),
        TestCards.BasicLandCapability("swamp", "Swamp", "B"),
        TestCards.BasicLandCapability("mountain", "Mountain", "R"),
        TestCards.BasicLandCapability("forest", "Forest", "G"),
    ];

    /// <summary>A bundle of the basic lands plus the capabilities derived for <paramref name="snapshots"/>.</summary>
    public static SnapshotBundle BasicsAnd(params IEnumerable<CatalogCardSnapshot> snapshots) =>
        TestCards.Bundle(Basics.Concat(snapshots.Select(Derived)));

    public static ManaAbility TapFor(params ImmutableArray<ManaProduction> produces) => new(new ManaAbilityCost(true, null, null), produces, null, []);

    public static ManaProduction Produce(string color, long amount = 1, ManaRestriction? restriction = null) => new(color, amount, null, restriction);

    public static ManaProduction ChoiceOf(params ImmutableArray<string> choices) => new("choice", 1, choices, null);

    /// <summary>Test characteristics for a castable spell with a mana cost.</summary>
    public static ObjectCharacteristics Spell(string manaCost, params ImmutableArray<string> cardTypes) => new()
    {
        IsCastable = true,
        ManaCost = manaCost,
        CardTypes = cardTypes,
    };

    /// <summary>Test characteristics for a permanent with the given abilities and effects.</summary>
    public static ObjectCharacteristics Permanent(ImmutableArray<CapabilityAbility> abilities, ImmutableArray<CapabilityEffect> effects = default) => new()
    {
        Abilities = abilities,
        Effects = effects.IsDefault ? [] : effects,
    };

    public static GameState WithPool(GameState game, string playerId, ManaPool pool) =>
        game with { ManaPools = game.ManaPools.SetItem(playerId, pool) };

    public static GameState WithLife(GameState game, string playerId, long life) =>
        WithPlayer(game, playerId, player => player with { Life = life });

    public static ManaPool Pool(GameState game, string playerId) => game.ManaPoolOf(playerId);

    public static GameObject Object(GameState game, string playerId, Zone zone, int index)
    {
        var zones = game.Players[playerId].Zones;
        return zone switch
        {
            Zone.Hand => zones.Hand[index],
            Zone.Battlefield => zones.Battlefield[index],
            Zone.Command => zones.Command[index],
            Zone.Graveyard => zones.Graveyard[index],
            Zone.Library => zones.Library[index],
            _ => throw new ArgumentOutOfRangeException(nameof(zone), zone, "No objects are read from this zone."),
        };
    }

    public static GameObject OnBattlefield(GameState game, string objectId) =>
        game.Players.Values.SelectMany(static player => player.Zones.Battlefield).Single(card => card.Id == objectId);

    public static RulesResult<GameState> PlayLand(GameState game, string playerId, string objectId, params ImmutableArray<(string Key, RulesValue Value)> inputs) =>
        Apply(game, "play_land:" + objectId, playerId, ActionTypes.PlayLand, [("object_id", objectId), .. inputs]);

    public static RulesResult<GameState> ActivateMana(GameState game, string playerId, string objectId, long index, params ImmutableArray<(string Key, RulesValue Value)> inputs) =>
        Apply(game, "activate_mana:" + objectId + ":" + Index(index), playerId, ActionTypes.ActivateManaAbility, [("object_id", objectId), ("ability_index", index), .. inputs]);

    public static RulesResult<GameState> Activate(GameState game, string playerId, string objectId, long index, string sourceZone, params ImmutableArray<(string Key, RulesValue Value)> inputs) =>
        Apply(game, "activate:" + objectId + ":" + Index(index), playerId, ActionTypes.ActivateAbility, [("object_id", objectId), ("ability_index", index), ("source_zone", sourceZone), .. inputs]);

    public static RulesResult<GameState> Cast(GameState game, string playerId, string objectId, string sourceZone, params ImmutableArray<(string Key, RulesValue Value)> inputs) =>
        Apply(game, "cast:" + objectId, playerId, ActionTypes.CastSpell, [("object_id", objectId), ("source_zone", sourceZone), .. inputs]);

    /// <summary>Every living player passes priority once through the untrusted boundary, in APNAP order.</summary>
    public static GameState PassRoundLegal(GameState game)
    {
        foreach (var playerId in game.ApnapOrder())
        {
            game = AssertSuccess(ApplyLegal(game, playerId, "pass_priority"));
        }

        return game;
    }

    /// <summary>
    /// Resolves p1's single search item and checks the outcome: the public view never named the
    /// chosen library card, the card entered tapped or untapped as expected, the rest of the library
    /// was shuffled under the item's search scope, and nothing deferred.
    /// </summary>
    public static GameState ResolveSearch(GameState game, string selectedId, string cardId, bool tapped)
    {
        var item = Assert.Single(game.Stack);
        Assert.Equal(selectedId, item.Payload.SelectedLibraryCardId);
        Assert.DoesNotContain("\"" + selectedId + "\"", TestGames.Canonical(RulesEngine.View(game, Viewer.Public)), StringComparison.Ordinal);
        var expectedLibrary = game
            .ShuffleLibrary(game.Players["p1"].Zones.Library.Where(card => card.Id != selectedId), "search:" + item.Id, "p1")
            .Select(static card => card.CardId);

        game = PassRoundLegal(game);

        Assert.Empty(game.Stack);
        var found = Assert.Single(game.Players["p1"].Zones.Battlefield, card => card.Id == selectedId);
        Assert.Equal((cardId, Zone.Battlefield, tapped), (found.CardId, found.Zone, found.Tapped));
        Assert.Equal(expectedLibrary, game.Players["p1"].Zones.Library.Select(static card => card.CardId));
        Assert.Empty(EventsOfType(game, GameEventTypes.CapabilityEffectDeferred));
        return game;
    }

    public static GameAction LegalAction(GameState game, string playerId, string actionId) =>
        RulesEngine.LegalActions(game, playerId, Viewer.Seat(playerId)).Single(action => action.Id == actionId);

    public static ImmutableArray<GameEvent> EventsOfType(GameState game, string type) => [.. game.Events.Where(e => e.Type == type)];

    /// <summary>Asserts a failure with <paramref name="code"/> and returns its detail.</summary>
    public static RulesValue? FailureDetail<T>(string code, RulesResult<T> result)
    {
        AssertFails(code, result);
        return result.Error!.Detail;
    }

    public static string Slug(string name) => new([.. name.ToLowerInvariant().Select(static c => char.IsLetterOrDigit(c) ? c : '-')]);

    private static string Index(long index) => index.ToString(CultureInfo.InvariantCulture);

    private static RulesResult<GameState> Apply(GameState game, string id, string playerId, string type, ImmutableArray<(string Key, RulesValue Value)> args) =>
        RulesEngine.ApplyAction(game, TestGames.Action(id, playerId, type, RulesValue.Map(args)));
}
