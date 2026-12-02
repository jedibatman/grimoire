using System.Collections.Immutable;
using System.Text.Json;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Architecture;

namespace Grimoire.GameRules.Tests.Compilation;

/// <summary>
/// The rules-test mapping of the 48 walk-fixture cards in <c>tests/Fixtures/playtest/walks/cards.json</c>
/// onto <see cref="CatalogCardFacts"/>, member for member as the server tests'
/// <c>PlaytestGameFixtures.Facts</c> maps them (design Decision 8). The fixture manifest and the Verified
/// registry read the cards through it.
/// </summary>
internal static class WalkFixtureFacts
{
    public static string FixtureDirectory => Path.Combine(RepositoryPaths.Root, "tests", "Fixtures", "playtest", "walks");

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    /// <summary>The fixture cards in file order.</summary>
    public static ImmutableArray<CatalogCardFacts> Cards { get; } = Load();

    private static ImmutableArray<CatalogCardFacts> Load()
    {
        var cards = JsonSerializer.Deserialize<ImmutableArray<FixtureCard>>(
            File.ReadAllText(Path.Combine(FixtureDirectory, "cards.json")),
            Json);
        return [.. cards.Select(static card => Facts(card))];
    }

    /// <summary>One fixture card's facts.</summary>
    public static CatalogCardFacts Facts(FixtureCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return new CatalogCardFacts
        {
            OracleCardId = card.Id,
            Name = card.Name,
            Layout = "normal",
            OracleText = card.OracleText,
            Power = card.Power,
            Toughness = card.Toughness,
            Keywords = card.Keywords?.ToImmutableArray() ?? [],
            ColorIdentity = card.ColorIdentity?.ToImmutableArray() ?? [],
            PayloadName = card.Name,
            PayloadManaCost = card.ManaCost,
            PayloadTypeLine = card.TypeLine,
        };
    }

    /// <summary>One fixture card's printed facts, as the fixture file holds them.</summary>
    internal sealed record FixtureCard(
        string Id,
        string Name,
        string TypeLine,
        string? ManaCost,
        string? OracleText,
        string? Power,
        string? Toughness,
        string[]? Keywords,
        string[]? ColorIdentity);
}
