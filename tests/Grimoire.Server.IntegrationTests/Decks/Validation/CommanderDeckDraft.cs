using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Validation;
using Grimoire.Server.IntegrationTests.Catalog.Support;
using Microsoft.Extensions.Time.Testing;

namespace Grimoire.Server.IntegrationTests.Decks.Validation;

/// <summary>Card facts for validation tests, with identifiers derived from the card name.</summary>
internal static class TestCards
{
    public static readonly ImmutableSortedDictionary<string, string> CommanderLegal = Legalities(("commander", "legal"));

    public static CatalogCardFacts NivMizzet { get; } = Card("Niv-Mizzet, Parun", "Legendary Creature — Dragon Wizard", ["U", "R"]);

    public static CatalogCardFacts Kefnet { get; } = Card(
        "Kefnet the Mindful",
        "Legendary Creature — Zombie God",
        ["U"],
        "Flying, indestructible\nKefnet the Mindful can't attack or block unless you have seven or more cards in hand.\n{3}{U}: Draw a card, then you may return a land you control to its owner's hand.",
        "{2}{U}");

    public static CatalogCardFacts Karn { get; } = Card("Karn, Silver Golem", "Legendary Artifact Creature — Golem", []);

    public static CatalogCardFacts Kinnan { get; } = Card("Kinnan, Bonder Prodigy", "Legendary Creature — Human Druid", ["G", "U"]);

    public static CatalogCardFacts Island { get; } = Card("Island", "Basic Land — Island", []);

    public static CatalogCardFacts Mountain { get; } = Card("Mountain", "Basic Land — Mountain", []);

    public static CatalogCardFacts Plains { get; } = Card("Plains", "Basic Land — Plains", []);

    public static CatalogCardFacts Forest { get; } = Card("Forest", "Basic Land — Forest", []);

    public static CatalogCardFacts Wastes { get; } = Card("Wastes", "Basic Land", []);

    public static CatalogCardFacts SnowCoveredIsland { get; } = Card("Snow-Covered Island", "Basic Snow Land — Island", []);

    public static CatalogCardFacts SolRing { get; } = Card("Sol Ring", "Artifact", [], "{T}: Add {C}{C}.", "{1}");

    public static CatalogCardFacts Counterspell { get; } = Card("Counterspell", "Instant", ["U"], "Counter target spell.", "{U}{U}");

    public static CatalogCardFacts Flash { get; } = Card(
        "Flash",
        "Instant",
        ["U"],
        "You may put a creature card from your hand onto the battlefield. If you do, sacrifice it unless you pay its mana cost reduced by up to {2}.",
        "{1}{U}");

    public static CatalogCardFacts CommandTower { get; } = Card(
        "Command Tower",
        "Land",
        [],
        "{T}: Add one mana of any color in your commander's color identity.");

    public static CatalogCardFacts Lutri { get; } = Card("Lutri, the Spellchaser", "Legendary Creature — Elemental Otter", ["U", "R"]);

    /// <summary>
    /// The card capability support contract over a manifest with a row for each named card above,
    /// <c>covered</c> when it compiles Complete; a card made inline has no row.
    /// </summary>
    public static ICardCapabilitySupport CapabilitySupport { get; } = TestSupportManifests.Support(
    [
        NivMizzet, Kefnet, Karn, Kinnan, Island, Mountain, Plains, Forest, Wastes, SnowCoveredIsland, SolRing,
        Counterspell, Flash, CommandTower, Lutri,
    ]);

    /// <summary>A card with oracle-text-free facts unless given, Commander-legal unless given.</summary>
    public static CatalogCardFacts Card(
        string name,
        string typeLine,
        string[] colorIdentity,
        string? oracleText = null,
        string? manaCost = null,
        ImmutableSortedDictionary<string, string>? legalities = null) => new()
        {
            OracleCardId = IdOf(name).ToString("D"),
            Name = name,
            Layout = "normal",
            OracleText = oracleText,
            ColorIdentity = [.. colorIdentity],
            Legalities = legalities ?? CommanderLegal,
            PayloadName = name,
            PayloadManaCost = manaCost,
            PayloadTypeLine = typeLine,
        };

    public static ImmutableSortedDictionary<string, string> Legalities(params (string Format, string Status)[] statuses) =>
        statuses.ToImmutableSortedDictionary(static pair => pair.Format, static pair => pair.Status, StringComparer.Ordinal);

    public static Guid IdOf(string name) => new(SHA256.HashData(Encoding.UTF8.GetBytes(name)).AsSpan(0, 16));

    public static Guid IdOf(CatalogCardFacts card) => Guid.Parse(card.OracleCardId);
}

/// <summary>
/// A deck construction under assembly, with the facts of each card it holds. Identifiers and
/// timestamps are fixed so every report is reproducible.
/// </summary>
internal sealed class CommanderDeckDraft(string format = "commander")
{
    public static readonly DateTimeOffset At = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);

    private readonly List<DeckConstructionEntry> entries = [];
    private readonly List<DeckConstructionCommander> commanders = [];
    private readonly Dictionary<Guid, CatalogCardFacts> facts = [];
    private int rows;

    public IReadOnlyCollection<CatalogCardFacts> Facts => [.. facts.Values];

    public CommanderDeckDraft Commander(CatalogCardFacts card, string role = "commander")
    {
        facts[TestCards.IdOf(card)] = card;
        commanders.Add(new DeckConstructionCommander(
            NextId(),
            commanders.Count,
            role,
            NextId(),
            TestCards.IdOf(card),
            null,
            At));
        return this;
    }

    public CommanderDeckDraft Entry(CatalogCardFacts card, int quantity, string section = "mainboard", Guid? printId = null)
    {
        facts[TestCards.IdOf(card)] = card;
        entries.Add(new DeckConstructionEntry(NextId(), section, TestCards.IdOf(card), printId, quantity));
        return this;
    }

    /// <summary>Drops a card's facts, as when the catalog no longer holds it.</summary>
    public CommanderDeckDraft WithoutFacts(CatalogCardFacts card)
    {
        facts.Remove(TestCards.IdOf(card));
        return this;
    }

    public DeckConstruction Construction() => Construction(entries);

    public DeckConstruction Construction(IEnumerable<DeckConstructionEntry> entryOrder) => new(
        Guid.Parse("d0000000-0000-0000-0000-000000000001"),
        "Validation deck",
        format,
        At,
        At,
        "fingerprint",
        [.. entryOrder],
        [.. commanders]);

    public IReadOnlyList<DeckConstructionEntry> Entries => entries;

    public DeckCommanderValidationReport Validate(DeckCommanderBanlistSnapshot? banlistSnapshot = null, bool commanderReady = true) =>
        Validator().Validate(Construction(), Facts, banlistSnapshot, commanderReady);

    public static DeckCommanderValidator Validator() => new(new FakeTimeProvider(At), TestCards.CapabilitySupport);

    private Guid NextId() => Guid.Parse($"c0000000-0000-0000-0000-{++rows:D12}");
}

/// <summary>Banlist snapshots for validation tests.</summary>
internal static class TestBanlists
{
    public static readonly Guid SnapshotId = Guid.Parse("b1000000-0000-0000-0000-000000000001");

    public static DeckCommanderBanlistSnapshot Snapshot(params DeckCommanderBanlistEntry[] entries) => new(
        SnapshotId,
        "commander",
        "manual",
        "fixture://commander-banlist",
        "synthetic",
        new string('0', 64),
        new DateOnly(2026, 11, 1),
        "completed",
        CommanderDeckDraft.At,
        entries.Length,
        entries.Count(static entry => entry.ResolutionStatus is "unresolved" or "ambiguous"),
        entries);

    public static DeckCommanderBanlistEntry Banned(CatalogCardFacts card) =>
        Entry(card, "banned");

    public static DeckCommanderBanlistEntry Entry(CatalogCardFacts card, string restrictionKind, string resolutionStatus = "resolved") => new(
        resolutionStatus == "resolved" ? TestCards.IdOf(card) : null,
        card.Name,
        card.Name.ToLowerInvariant(),
        restrictionKind,
        restrictionKind == "companion_only" ? "Banned as companion." : null,
        null,
        resolutionStatus,
        null);
}
