using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>Viewer projections: libraries stay hidden, and hands are shown only to their owner.</summary>
public sealed partial record GameState
{
    /// <summary>
    /// The projection for one viewer. The omniscient viewer sees everything: every library and hand,
    /// whole stack items, and the latest event hash. A seat sees its own hand; everyone else,
    /// including a seat identifier that names no seat, sees only counts.
    /// </summary>
    internal GameView View(Viewer viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        var omniscient = viewer.Kind == ViewerKind.Omniscient;
        return new GameView
        {
            Status = Status,
            Format = Format,
            StateHash = StateHash,
            Turn = Turn,
            ActivePlayerId = ActivePlayerId,
            PriorityPlayerId = PriorityPlayerId,
            Setup = Setup,
            Combat = Combat,
            Commander = Commander,
            Stack =
            [
                .. Stack.Select(item => new StackItemView
                {
                    Id = item.Id,
                    Type = item.Type,
                    ControllerId = item.ControllerId,
                    Card = item.Card,
                    Targets = item.Payload.Targets,
                    Item = omniscient ? item : null,
                }),
            ],
            Players = SortedKeyed.From(Players.Select(entry => KeyValuePair.Create(entry.Key, PlayerViewOf(entry.Value, viewer)))),
            EventCount = Events.Count,
            LatestEventHash = omniscient && !Events.IsEmpty ? Events[^1].Hash : null,
        };
    }

    private PlayerView PlayerViewOf(PlayerState player, Viewer viewer)
    {
        var omniscient = viewer.Kind == ViewerKind.Omniscient;
        var zones = player.Zones;
        return new PlayerView
        {
            Id = player.Id,
            SeatIndex = player.SeatIndex,
            Life = player.Life,
            HasLost = player.HasLost,
            Zones = new PlayerZonesView
            {
                Library = omniscient ? zones.Library : null,
                LibraryCount = zones.Library.Length,
                Hand = omniscient || viewer.IsSeatOf(player.Id) ? zones.Hand : null,
                HandCount = zones.Hand.Length,
                Battlefield = [.. zones.Battlefield.Select(PermanentViewOf)],
                Graveyard = zones.Graveyard,
                Exile = zones.Exile,
                Command = zones.Command,
            },
        };
    }
}
