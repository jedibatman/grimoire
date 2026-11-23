using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Tests.Support;

/// <summary>
/// Games for tests: standard Commander seats, creation that asserts success, and direct state edits
/// expressed as <c>with</c> expressions over created games.
/// </summary>
internal static class TestGames
{
    /// <summary>A bundle with fixed manifests and no capabilities.</summary>
    public static SnapshotBundle Bundle => TestCards.Bundle();

    /// <summary>Four Commander seats with small libraries; p1's commander has a name.</summary>
    public static ImmutableArray<Seat> Seats =>
    [
        new()
        {
            PlayerId = "p1",
            Life = 40,
            Library = TestCards.Cards("island", "mountain", "sol-ring", "arcane-denial", "command-tower", "izzet-signet", "counterspell", "brainstorm", "opt", "ponder"),
            Commanders = [TestCards.Card("niv", "Niv-Mizzet, Parun")],
        },
        new()
        {
            PlayerId = "p2",
            Life = 40,
            Library = TestCards.Cards("forest", "plains", "arcane-signet", "swamp", "cultivate", "sol-ring-2", "fellwar-stone"),
            Commanders = TestCards.Cards("tymna"),
        },
        new()
        {
            PlayerId = "p3",
            Life = 40,
            Library = TestCards.Cards("swamp", "island-2", "dimir-signet", "preordain", "doom-blade", "island-3", "swamp-2"),
            Commanders = TestCards.Cards("kraum"),
        },
        new()
        {
            PlayerId = "p4",
            Life = 40,
            Library = TestCards.Cards("forest-2", "mountain-2", "gruul-signet", "bolt", "birds", "forest-3", "mountain-3"),
            Commanders = TestCards.Cards("kodama"),
        },
    ];

    /// <summary>Four seats p1 to p4 with the given libraries; p1 commands niv and p2 commands tymna.</summary>
    public static ImmutableArray<Seat> SeatsWithLibraries(params ImmutableArray<ImmutableArray<string>> libraries) =>
    [
        .. Enumerable.Range(0, 4).Select(index => new Seat
        {
            PlayerId = "p" + (index + 1).ToString(CultureInfo.InvariantCulture),
            Library = index < libraries.Length ? TestCards.Cards(libraries[index]) : [],
            Commanders = index switch
            {
                0 => TestCards.Cards("niv"),
                1 => TestCards.Cards("tymna"),
                _ => [],
            },
        }),
    ];

    /// <summary>Creates a Commander game and asserts that creation succeeds.</summary>
    public static GameState New(string seed, ImmutableArray<Seat>? seats = null, SnapshotBundle? bundle = null)
    {
        var result = RulesEngine.NewGame(bundle ?? Bundle, Format.Commander, seats ?? Seats, seed);
        Assert.True(result.IsSuccess, result.Error?.Code);
        return result.Value;
    }

    /// <summary>Closes setup as if every player had kept.</summary>
    public static GameState CompleteSetup(GameState game) => game with { Setup = game.Setup with { Phase = SetupPhase.Complete } };

    /// <summary>Replaces one zone of a player with test objects identified as <c>{player}:{zone}:{index}</c>.</summary>
    public static GameState WithZone(GameState game, string playerId, Zone zone, params IEnumerable<SeatCard> cards)
    {
        var objects = cards.Select((card, index) => new GameObject
        {
            Id = playerId + ":" + CanonicalNames.Of(zone) + ":" + index.ToString(CultureInfo.InvariantCulture),
            CardId = card.CardId,
            Name = card.Name,
            OwnerId = playerId,
            ControllerId = playerId,
            Zone = zone,
            CommanderDesignationId = card.CommanderDesignationId,
            AttachedToId = card.AttachedToId,
            Characteristics = card.Characteristics ?? new ObjectCharacteristics(),
        }).ToImmutableArray();
        var player = game.Players[playerId];
        var zones = zone switch
        {
            Zone.Library => player.Zones with { Library = objects },
            Zone.Hand => player.Zones with { Hand = objects },
            Zone.Battlefield => player.Zones with { Battlefield = objects },
            Zone.Graveyard => player.Zones with { Graveyard = objects },
            Zone.Exile => player.Zones with { Exile = objects },
            Zone.Command => player.Zones with { Command = objects },
            _ => throw new ArgumentOutOfRangeException(nameof(zone), zone, "Objects cannot be placed in this zone."),
        };
        return game with { Players = game.Players.SetItem(playerId, player with { Zones = zones }) };
    }

    /// <summary>A trusted action, as a test or a replay builds one.</summary>
    public static GameAction Action(string id, string playerId, string type, RulesMap? args = null) =>
        new() { Id = id, PlayerId = playerId, Type = type, Args = args ?? RulesValue.EmptyMap };

    /// <summary>Applies trusted actions in order and asserts that each succeeds.</summary>
    public static GameState ApplyAll(GameState game, params IEnumerable<GameAction> actions)
    {
        foreach (var action in actions)
        {
            var result = RulesEngine.ApplyAction(game, action);
            Assert.True(result.IsSuccess, $"{action.Id}: {result.Error?.Code}");
            game = result.Value;
        }

        return game;
    }

    /// <summary>Every living player passes priority once, in APNAP order.</summary>
    public static GameState PassPriorityRound(GameState game) =>
        ApplyAll(game, game.ApnapOrder().Select(static playerId => Action("pass_priority", playerId, "pass_priority")));

    /// <summary>The canonical JSON text of a state, view, or event, for whole-value comparisons.</summary>
    public static string Canonical(ICanonicalRecord record) => System.Text.Encoding.UTF8.GetString(CanonicalWriter.BytesOf(record));
}
