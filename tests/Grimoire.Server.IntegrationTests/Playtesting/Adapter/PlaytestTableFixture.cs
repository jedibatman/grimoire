using System.Collections;
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Validation;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.IntegrationTests.Catalog.Support;

namespace Grimoire.Server.IntegrationTests.Playtesting.Adapter;

/// <summary>
/// A four-deck table built from fake catalog facts: a human deck with a commander print,
/// two Islands at one print, and a Sol Ring, and three opponents that share the commander.
/// Facts also cover two cards that sit only in the human deck's sideboard and maybeboard, which
/// never reach <see cref="PlaytestDeck"/>.
/// </summary>
internal static class PlaytestTableFixture
{
    public const string Seed = "playtest-seed";

    public static readonly DateTimeOffset UpdatedAt = new(2026, 11, 24, 8, 15, 30, TimeSpan.Zero);

    public static readonly Guid CommanderPrintId = IdOf("print:Test Commander");

    public static readonly Guid IslandPrintId = IdOf("print:Island");

    public static readonly ImmutableSortedDictionary<string, string> CommanderLegal =
        ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, [KeyValuePair.Create("commander", "legal")]);

    public static DeckCatalogCardFacts Commander { get; } =
        Facts("Test Commander", "Legendary Creature — Human Wizard", "{1}{U}", 2m, ImmutableArray.Create("U"));

    public static DeckCatalogCardFacts Island { get; } = Facts("Island", "Basic Land — Island", null, 0m);

    public static DeckCatalogCardFacts SolRing { get; } = Facts("Sol Ring", "Artifact", "{1}", 1m);

    public static DeckCatalogCardFacts SideboardOnly { get; } = Facts("Sideboard Only", "Artifact", "{2}", 2m);

    public static DeckCatalogCardFacts MaybeOnly { get; } = Facts("Maybe Only", "Artifact", "{3}", 3m);

    public static PlaytestDeck HumanDeck { get; } = Deck(
        "Human Deck",
        [CommanderRow("Human Deck", Commander, 0, CommanderPrintId)],
        [Entry("Human Deck", Island, 2, IslandPrintId), Entry("Human Deck", SolRing, 1)]);

    public static ImmutableArray<PlaytestDeck> OpponentDecks { get; } =
    [
        Deck("Opponent A", [CommanderRow("Opponent A", Commander, 0)], [Entry("Opponent A", Island, 3)]),
        Deck("Opponent B", [CommanderRow("Opponent B", Commander, 0)], [Entry("Opponent B", SolRing, 1)]),
        Deck("Opponent C", [CommanderRow("Opponent C", Commander, 0)], [Entry("Opponent C", Island, 1)]),
    ];

    public static RulesetManifest Ruleset { get; } = new()
    {
        RulesVersion = "synthetic-rules-v1",
        EffectiveDate = new DateOnly(2026, 4, 17),
        SourceKind = "manual",
        SourceUri = "manual",
        SourceSha256 = new string('a', 64),
        ParserVersion = "structural-v1",
        Status = "completed",
        RuleCount = 1,
        HeadingCount = 1,
    };

    public static BanlistManifest Banlist { get; } = new()
    {
        Id = IdOf("banlist").ToString("D"),
        Version = "commander-banlist-v1",
        Format = "commander",
        SourceKind = "manual",
        SourceUri = "manual",
        SourceVersion = "commander-banlist-v1",
        SourceSha256 = new string('b', 64),
        EffectiveDate = new DateOnly(2026, 6, 2),
        Status = "completed",
        EntryCount = 1,
        UnresolvedEntryCount = 0,
        Entries =
        [
            new BanlistEntryManifest
            {
                OracleCardId = IdOf("Test Ban").ToString("D"),
                SourceName = "Test Ban",
                NormalizedName = "test ban",
                RestrictionKind = "banned",
                ResolutionStatus = "resolved",
            },
        ],
    };

    public static IReadOnlyDictionary<Guid, DeckCatalogCardFacts> CardFacts { get; } =
        FactsById(Commander, Island, SolRing, SideboardOnly, MaybeOnly);

    /// <summary>The card capability support contract over a manifest that covers every fixture card.</summary>
    public static ICardCapabilitySupport CapabilitySupport { get; } =
        TestSupportManifests.Support(CardFacts.Values.Select(DeckCatalogCardFactsMapping.ToCatalogCardFacts));

    /// <summary>An adapter over <see cref="CapabilitySupport"/>.</summary>
    public static PlaytestAdapter NewAdapter() => new(CapabilitySupport);

    public static PlaytestTableInput Input(
        BanlistManifest? banlist = null,
        RulesetManifest? ruleset = null,
        string seed = Seed) =>
        new(HumanDeck, OpponentDecks, CardFacts, ruleset ?? Ruleset, banlist ?? Banlist, seed);

    /// <summary>A stable identifier derived from a label, so names map to fixed Oracle cards.</summary>
    public static Guid IdOf(string label) => new(SHA256.HashData(Encoding.UTF8.GetBytes(label)).AsSpan(0, 16));

    public static DeckCatalogCardFacts Facts(
        string name,
        string typeLine,
        string? manaCost,
        decimal cmc,
        ImmutableArray<string>? colorIdentity = null) => new()
        {
            OracleCardId = IdOf(name).ToString("D"),
            Name = name,
            Layout = "normal",
            OracleText = "",
            ColorIdentity = colorIdentity ?? [],
            Legalities = CommanderLegal,
            Cmc = cmc,
            PayloadName = name,
            PayloadManaCost = manaCost,
            PayloadTypeLine = typeLine,
        };

    public static IReadOnlyDictionary<Guid, DeckCatalogCardFacts> FactsById(params IEnumerable<DeckCatalogCardFacts> facts) =>
        facts.ToDictionary(static fact => Guid.Parse(fact.OracleCardId));

    public static PlaytestDeck Deck(
        string name,
        ImmutableArray<PlaytestDeckCommander> commanders,
        ImmutableArray<PlaytestDeckEntry> mainboard) =>
        new(IdOf("deck:" + name), name, "commander", UpdatedAt, commanders, mainboard);

    public static PlaytestDeckCommander CommanderRow(
        string deckName,
        DeckCatalogCardFacts card,
        int position,
        Guid? printId = null,
        string role = "commander") =>
        new(
            IdOf($"commander:{deckName}:{card.Name}:{position}"),
            position,
            role,
            IdOf($"designation:{deckName}:{card.Name}:{position}"),
            Guid.Parse(card.OracleCardId),
            printId,
            UpdatedAt,
            card.Name);

    public static PlaytestDeckEntry Entry(string deckName, DeckCatalogCardFacts card, int quantity, Guid? printId = null) =>
        new(IdOf($"entry:{deckName}:{card.Name}:{printId}"), Guid.Parse(card.OracleCardId), printId, quantity, card.Name);

    /// <summary>
    /// A structural rendering of a value: public members by name, lists item by item, and no
    /// type names, so a Catalog record and its library counterpart render alike. Records holding
    /// immutable arrays compare arrays by reference, so tests compare renderings.
    /// </summary>
    public static string Render(object? value) => value switch
    {
        null => "null",
        string text => "\"" + text + "\"",
        bool flag => flag ? "true" : "false",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        IEnumerable items => "[" + string.Join(",", items.Cast<object?>().Select(Render)) + "]",
        _ => "{" + string.Join(
            ",",
            value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(static property => property.GetIndexParameters().Length == 0)
                .OrderBy(static property => property.Name, StringComparer.Ordinal)
                .Select(property => property.Name + "=" + Render(property.GetValue(value)))) + "}",
    };
}
