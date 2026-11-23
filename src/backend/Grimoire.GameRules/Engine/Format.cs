using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>A game format: its key and the numbers the engine reads from it.</summary>
public sealed record Format : ICanonicalRecord
{
    private const string CommanderName = "commander";

    /// <summary>The format key, such as <c>commander</c>.</summary>
    public required string Name { get; init; }

    public long? PlayerCount { get; init; }

    public long? StartingLife { get; init; }

    public long? DeckSize { get; init; }

    /// <summary>Commander free-for-all: four players, 40 life, 100-card decks.</summary>
    public static Format Commander => new() { Name = CommanderName, PlayerCount = 4, StartingLife = 40, DeckSize = 100 };

    /// <summary>The format a key names, or null when the engine does not implement it.</summary>
    public static Format? FromName(string name) =>
        string.Equals(name, CommanderName, StringComparison.Ordinal) ? Commander : null;

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("name", Name)
        .Field("playerCount", PlayerCount)
        .Field("startingLife", StartingLife)
        .Field("deckSize", DeckSize)
        .EndObject();
}
