using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Game;
using Grimoire.Server.IntegrationTests.Catalog.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Playtesting.Game;

/// <summary>
/// The curated walk fixtures under <c>tests/Fixtures/playtest/walks</c>, built into tables
/// straight from rules library calls: card facts normalized by <see cref="CardSnapshotNormalizer"/>,
/// a capability bundle compiled through <see cref="ICardCapabilitySupport.Build"/> against the walk
/// fixture support manifest (<c>rules_support_manifest.jsonl</c> beside the cards), a catalog
/// manifest, and four Commander seats. The fixture commanders are plain two-color creatures, so the table exercises
/// commander casting without any readiness rule; tables here never pass through readiness.
/// </summary>
internal static class PlaytestGameFixtures
{
    private static readonly string[] FixturePath = ["tests", "Fixtures", "playtest", "walks"];

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private static readonly Lazy<string> Directory = new(FindDirectory);

    private static readonly Lazy<ImmutableArray<FixtureCard>> LoadedCards = new(() => Load<FixtureCard>("cards.json"));

    private static readonly Lazy<ImmutableArray<FixtureDeck>> LoadedDecks = new(() => Load<FixtureDeck>("decks.json"));

    private static readonly Lazy<ImmutableArray<FixtureWalk>> LoadedWalks = new(() => Load<FixtureWalk>("walks.json"));

    private static readonly Lazy<SnapshotBundle> LoadedBundle = new(BuildBundle);

    public static ImmutableArray<FixtureCard> Cards => LoadedCards.Value;

    public static ImmutableArray<FixtureDeck> Decks => LoadedDecks.Value;

    public static ImmutableArray<FixtureWalk> Walks => LoadedWalks.Value;

    /// <summary>One bundle over every fixture card.</summary>
    public static SnapshotBundle Bundle => LoadedBundle.Value;

    /// <summary>The fixture card with this identifier.</summary>
    public static FixtureCard Card(string id) => Cards.Single(card => card.Id == id);

    /// <summary>The library facts of one fixture card.</summary>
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

    /// <summary>The four fixture decks with <paramref name="humanDeck"/> at <c>p1</c> and the rest after it in fixture order.</summary>
    public static PlaytestTable Table(string seed, int humanDeck = 0) =>
        Table(seed, [.. Enumerable.Range(0, 4).Select(offset => Decks[(humanDeck + offset) % Decks.Length])]);

    /// <summary>A table of four decks, the first at <c>p1</c>.</summary>
    public static PlaytestTable Table(string seed, ImmutableArray<FixtureDeck> seatDecks)
    {
        ArgumentNullException.ThrowIfNull(seed);
        Assert.Equal(4, seatDecks.Length);
        ImmutableArray<Seat> seats = [.. seatDecks.Select((deck, index) => SeatOf(PlayerId(index), deck))];
        ImmutableArray<PlaytestSeatAssignment> assignments =
        [
            .. seatDecks.Select((deck, index) => new PlaytestSeatAssignment(
                PlayerId(index),
                deck.Id,
                deck.Name,
                index == 0 ? PlaytestSeatController.Human : PlaytestSeatController.Ai,
                index == 0 ? null : PlaytestTableVersions.AiPolicy)),
        ];
        var deckFingerprints = seatDecks
            .Select(static deck => KeyValuePair.Create(deck.Id, DeckFingerprint(deck)))
            .ToImmutableSortedDictionary();
        var sessionFingerprint = CanonicalHash.Compute(
            PlaytestFingerprints.SessionTag,
            RulesValue.Map(
            [
                (PlaytestFingerprints.Seed, seed),
                (PlaytestFingerprints.PolicySettings, RulesValue.EmptyMap),
                (PlaytestFingerprints.AiPolicyVersion, PlaytestTableVersions.AiPolicy),
                (PlaytestFingerprints.SnapshotDigest, Bundle.Digest()),
                (PlaytestFingerprints.DeckFingerprints, RulesValue.List(deckFingerprints.Select(static pair => (RulesValue)pair.Value))),
            ]));
        return new PlaytestTable(Bundle, seats, assignments, deckFingerprints, sessionFingerprint, seed, PlaytestTableVersions.AiPolicy);
    }

    /// <summary>
    /// A table whose seats hold exactly the given libraries, each with the commander of the
    /// fixture deck at the same position; used to put known cards in opening hands.
    /// </summary>
    public static PlaytestTable CustomTable(string seed, params ImmutableArray<ImmutableArray<(string Card, int Count)>> libraries)
    {
        Assert.Equal(4, libraries.Length);
        return Table(seed, [.. libraries.Select((library, index) => Decks[index] with
        {
            Cards = [.. library.Select(static entry => new FixtureDeckEntry(entry.Card, entry.Count))],
        })]);
    }

    /// <summary>A service provider with logging and the game area, as the app registers it.</summary>
    public static ServiceProvider NewServices() =>
        new ServiceCollection().AddLogging().AddPlaytestGame().BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

    public static string PlayerId(int index) => "p" + (index + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>The canonical JSON of a value, for whole-value comparisons.</summary>
    public static string Canonical(RulesValue value) => System.Text.Encoding.UTF8.GetString(CanonicalWriter.Write(value));

    private static Seat SeatOf(string playerId, FixtureDeck deck)
    {
        var commander = Card(deck.Commander);
        return new Seat
        {
            PlayerId = playerId,
            Life = PlaytestTableVersions.StartingLife,
            Commanders = [new SeatCard { CardId = commander.Id, Name = commander.Name, CommanderDesignationId = deck.Id.ToString("D") }],
            Library =
            [
                .. deck.Cards.SelectMany(static entry => Enumerable.Repeat(entry.Card, entry.Count))
                    .Select(static id => Card(id))
                    .Select(static card => new SeatCard { CardId = card.Id, Name = card.Name }),
            ],
        };
    }

    private static string DeckFingerprint(FixtureDeck deck) => CanonicalHash.Compute(
        PlaytestFingerprints.DeckTag,
        RulesValue.Map(
        [
            (PlaytestFingerprints.DeckId, deck.Id.ToString("D")),
            (PlaytestFingerprints.Format, PlaytestTableVersions.Format),
            (PlaytestFingerprints.Commanders, RulesValue.List([(RulesValue)deck.Commander])),
            (PlaytestFingerprints.Mainboard, RulesValue.List(deck.Cards.Select(static entry => (RulesValue)RulesValue.Map(
            [
                (PlaytestFingerprints.OracleCardId, entry.Card),
                (PlaytestFingerprints.Quantity, (long)entry.Count),
            ])))),
        ]));

    private static SnapshotBundle BuildBundle()
    {
        var snapshots = Cards
            .Select(static card => CardSnapshotNormalizer.Normalize(Facts(card)))
            .OrderBy(static snapshot => snapshot.Name.ToUpperInvariant(), StringComparer.Ordinal)
            .ThenBy(static snapshot => snapshot.OracleCardId, StringComparer.Ordinal)
            .ToImmutableArray();
        return new SnapshotBundle
        {
            Ruleset = new RulesetManifest { RulesVersion = "fixture-rules-v1", SourceSha256 = new string('a', 64), ParserVersion = "structural-v1" },
            Banlist = new BanlistManifest { Version = "fixture-banlist-v1", Format = PlaytestTableVersions.Format },
            Catalog = new CatalogManifest
            {
                Version = PlaytestTableVersions.Catalog,
                CardsByOracleId = snapshots.ToImmutableSortedDictionary(static snapshot => snapshot.OracleCardId, static snapshot => snapshot, StringComparer.Ordinal),
            },
            Capabilities = TestSupportManifests.Support(TestSupportManifests.WalkFixture())
                .Build([.. Cards.Select(static card => Facts(card))], DateTimeOffset.UnixEpoch),
        };
    }

    private static ImmutableArray<T> Load<T>(string fileName) =>
        JsonSerializer.Deserialize<ImmutableArray<T>>(File.ReadAllText(Path.Combine(Directory.Value, fileName)), Json);

    private static string FindDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine([directory.FullName, .. FixturePath]);
            if (System.IO.Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("Could not find tests/Fixtures/playtest/walks above the test output directory.");
    }
}

/// <summary>One fixture card's printed facts.</summary>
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

/// <summary>One fixture deck: a commander and a 40-card library.</summary>
internal sealed record FixtureDeck(Guid Id, string Name, string Commander, ImmutableArray<FixtureDeckEntry> Cards);

internal sealed record FixtureDeckEntry(string Card, int Count);

/// <summary>
/// One seeded walk: the game seed, which fixture deck sits at <c>p1</c>, and the pinned
/// outcome: the applied action count and the final state hash.
/// </summary>
internal sealed record FixtureWalk(string Name, string Seed, int HumanDeck, int Actions, string FinalStateHash);
