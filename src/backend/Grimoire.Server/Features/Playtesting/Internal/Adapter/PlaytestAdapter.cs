using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;

namespace Grimoire.Server.Features.Playtesting.Internal.Adapter;

/// <summary>
/// Builds one table from four loaded decks and their catalog facts. Every order it produces
/// comes from sort keys, never from the order the inputs arrive in, so equal inputs give equal
/// seats, fingerprints, and bundle digests.
/// </summary>
/// <remarks>
/// <para>
/// Commanders order by position, designation time, case-folded Oracle name, Oracle card,
/// exact print, and row identifier. Mainboard entries order by case-folded Oracle name, Oracle
/// card, exact print, and entry identifier. Names fold with <see cref="TextCaseMapping.Downcase"/>
/// and compare in <see cref="TextCaseMapping.BinaryComparer"/> order; identifiers compare as
/// their lowercase hyphenated text, and an absent print sorts as empty text.
/// </para>
/// <para>
/// The capability bundle comes from <see cref="ICardCapabilitySupport.Build"/> over the mapped
/// card facts at the Unix epoch, so its version is its digest and the build time never varies.
/// </para>
/// <para>
/// A card without catalog facts gets no snapshot and no capability. Its seat cards still carry
/// its Oracle card identifier (with a null name), so the bundle simply lacks it; readiness
/// reports the missing card as a blocker, which keeps such a table from starting.
/// </para>
/// </remarks>
internal sealed class PlaytestAdapter(ICardCapabilitySupport capabilitySupport) : IPlaytestAdapter
{
    private const int OpponentCount = 3;

    private static readonly IComparer<string> Binary = TextCaseMapping.BinaryComparer;

    /// <summary>Binary order for optional text, with null before any text.</summary>
    private static readonly IComparer<string?> OptionalBinary = Comparer<string?>.Create(TextCaseMapping.CompareBinary);

    public PlaytestTable Build(PlaytestTableInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.HumanDeck);
        ArgumentNullException.ThrowIfNull(input.CardFacts);
        ArgumentNullException.ThrowIfNull(input.Seed);
        if (input.OpponentDecks.IsDefault || input.OpponentDecks.Length != OpponentCount)
        {
            throw new ArgumentException("A table has exactly three opponent decks.", nameof(input));
        }

        ImmutableArray<PlaytestDeck> decks = [input.HumanDeck, .. input.OpponentDecks];
        var facts = CatalogFacts(decks, input.CardFacts);
        var snapshots = Snapshots(facts);
        var bundle = new SnapshotBundle
        {
            Ruleset = input.Ruleset,
            Banlist = SortedEntries(input.Banlist),
            Catalog = new CatalogManifest
            {
                Version = PlaytestTableVersions.Catalog,
                CardsByOracleId = CardsByOracleId(snapshots),
            },
            Capabilities = capabilitySupport.Build(facts, DateTimeOffset.UnixEpoch),
        };

        var deckFingerprints = DeckFingerprints(decks);
        return new PlaytestTable(
            bundle,
            [.. decks.Select(static (deck, index) => SeatOf(deck, index))],
            [.. decks.Select(static (deck, index) => AssignmentOf(deck, index))],
            deckFingerprints,
            SessionFingerprint(input.Seed, bundle, decks, deckFingerprints),
            input.Seed,
            PlaytestTableVersions.AiPolicy);
    }

    public string DeckFingerprint(PlaytestDeck deck)
    {
        ArgumentNullException.ThrowIfNull(deck);
        return CanonicalHash.Compute(
            PlaytestFingerprints.DeckTag,
            RulesValue.Map(
                (PlaytestFingerprints.DeckId, Text(deck.Id)),
                (PlaytestFingerprints.Format, deck.Format),
                (PlaytestFingerprints.UpdatedAt, UpdatedAtText(deck.UpdatedAt)),
                (PlaytestFingerprints.Commanders, RulesValue.List(OrderedCommanders(deck).Select(CommanderRow))),
                (PlaytestFingerprints.Mainboard, RulesValue.List(OrderedMainboard(deck).Select(EntryRow)))));
    }

    public CatalogCardFacts MapFacts(DeckCatalogCardFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return new CatalogCardFacts
        {
            OracleCardId = facts.OracleCardId,
            Name = facts.Name,
            FaceNames = facts.FaceNames,
            Layout = facts.Layout,
            OracleText = facts.OracleText,
            Power = facts.Power,
            Toughness = facts.Toughness,
            Loyalty = facts.Loyalty,
            Defense = facts.Defense,
            Keywords = facts.Keywords,
            ColorIdentity = facts.ColorIdentity,
            Legalities = facts.Legalities,
            Cmc = facts.Cmc,
            PayloadName = facts.PayloadName,
            PayloadManaCost = facts.PayloadManaCost,
            PayloadTypeLine = facts.PayloadTypeLine,
            CardFaces = facts.CardFaces is { IsDefault: false } faces ? [.. faces.Select(MapFace)] : null,
        };
    }

    /// <summary>The commanders in sort-key order.</summary>
    internal static ImmutableArray<PlaytestDeckCommander> OrderedCommanders(PlaytestDeck deck) =>
    [
        .. OrEmpty(deck.Commanders)
            .OrderBy(static commander => commander.Position)
            .ThenBy(static commander => commander.InsertedAt.UtcTicks)
            .ThenBy(static commander => Folded(commander.Name), Binary)
            .ThenBy(static commander => Text(commander.OracleCardId), StringComparer.Ordinal)
            .ThenBy(static commander => Text(commander.CatalogPrintId), StringComparer.Ordinal)
            .ThenBy(static commander => Text(commander.Id), StringComparer.Ordinal),
    ];

    /// <summary>The positive-quantity mainboard entries in sort-key order.</summary>
    internal static ImmutableArray<PlaytestDeckEntry> OrderedMainboard(PlaytestDeck deck) =>
    [
        .. OrEmpty(deck.Mainboard)
            .Where(static entry => entry.Quantity > 0)
            .OrderBy(static entry => Folded(entry.Name), Binary)
            .ThenBy(static entry => Text(entry.OracleCardId), StringComparer.Ordinal)
            .ThenBy(static entry => Text(entry.CatalogPrintId), StringComparer.Ordinal)
            .ThenBy(static entry => Text(entry.Id), StringComparer.Ordinal),
    ];

    /// <summary>The instant as ISO 8601 UTC text at whole seconds, such as <c>2026-11-24T08:15:30Z</c>.</summary>
    internal static string UpdatedAtText(DateTimeOffset updatedAt) =>
        updatedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static CatalogCardFace MapFace(DeckCatalogCardFace face)
    {
        ArgumentNullException.ThrowIfNull(face);
        return new CatalogCardFace
        {
            Name = face.Name,
            ManaCost = face.ManaCost,
            TypeLine = face.TypeLine,
            OracleText = face.OracleText,
        };
    }

    /// <summary>
    /// The normalized snapshot of every distinct Oracle card the four decks' commanders and
    /// positive-quantity mainboards name and the facts cover, by case-folded name, then identifier.
    /// </summary>
    internal ImmutableArray<CatalogCardSnapshot> CatalogSnapshots(
        ImmutableArray<PlaytestDeck> decks,
        IReadOnlyDictionary<Guid, DeckCatalogCardFacts> cardFacts) =>
        Snapshots(CatalogFacts(decks, cardFacts));

    /// <summary>
    /// The library facts of every distinct Oracle card the four decks' commanders and
    /// positive-quantity mainboards name and the facts cover, in first-named order.
    /// </summary>
    private ImmutableArray<CatalogCardFacts> CatalogFacts(
        ImmutableArray<PlaytestDeck> decks,
        IReadOnlyDictionary<Guid, DeckCatalogCardFacts> cardFacts)
    {
        var oracleCardIds = decks
            .SelectMany(static deck => OrEmpty(deck.Commanders).Select(static commander => commander.OracleCardId)
                .Concat(OrderedMainboard(deck).Select(static entry => entry.OracleCardId)))
            .Distinct();
        return
        [
            .. oracleCardIds
                .Select(id => cardFacts.TryGetValue(id, out var facts) ? MapFacts(facts) : null)
                .OfType<CatalogCardFacts>(),
        ];
    }

    /// <summary>The normalized snapshots of <paramref name="facts"/>, by case-folded name, then identifier.</summary>
    private static ImmutableArray<CatalogCardSnapshot> Snapshots(ImmutableArray<CatalogCardFacts> facts) =>
    [
        .. facts
            .Select(CardSnapshotNormalizer.Normalize)
            .OrderBy(static snapshot => Folded(snapshot.Name), Binary)
            .ThenBy(static snapshot => snapshot.OracleCardId, StringComparer.Ordinal),
    ];

    private static ImmutableSortedDictionary<string, CatalogCardSnapshot> CardsByOracleId(ImmutableArray<CatalogCardSnapshot> snapshots)
    {
        var cards = ImmutableSortedDictionary.CreateBuilder<string, CatalogCardSnapshot>(StringComparer.Ordinal);
        foreach (var snapshot in snapshots)
        {
            cards[snapshot.OracleCardId] = snapshot;
        }

        return cards.ToImmutable();
    }

    /// <summary>
    /// The banlist with its entries by normalized name, source name, and Oracle card, then by
    /// every other member, so the bundle digest does not depend on the order the entries were
    /// read in. Every key compares in <see cref="TextCaseMapping.CompareBinary"/> order, with
    /// null before any text.
    /// </summary>
    private static BanlistManifest? SortedEntries(BanlistManifest? banlist) =>
        banlist is null
            ? null
            : banlist with
            {
                Entries =
                [
                    .. OrEmpty(banlist.Entries)
                        .OrderBy(static entry => entry.NormalizedName, OptionalBinary)
                        .ThenBy(static entry => entry.SourceName, OptionalBinary)
                        .ThenBy(static entry => entry.OracleCardId, OptionalBinary)
                        .ThenBy(static entry => entry.RestrictionKind, OptionalBinary)
                        .ThenBy(static entry => entry.Category, OptionalBinary)
                        .ThenBy(static entry => entry.ConditionText, OptionalBinary)
                        .ThenBy(static entry => entry.ResolutionStatus, OptionalBinary)
                        .ThenBy(static entry => entry.ResolutionNotes, OptionalBinary),
                ],
            };

    private static Seat SeatOf(PlaytestDeck deck, int index) => new()
    {
        PlayerId = PlayerId(index),
        Life = PlaytestTableVersions.StartingLife,
        Commanders =
        [
            .. OrderedCommanders(deck).Select(static commander => new SeatCard
            {
                CardId = Text(commander.OracleCardId),
                Name = commander.Name,
                CommanderDesignationId = Text(commander.DesignationId),
            }),
        ],
        Library =
        [
            .. OrderedMainboard(deck).SelectMany(static entry => Enumerable.Repeat(
                new SeatCard { CardId = Text(entry.OracleCardId), Name = entry.Name },
                entry.Quantity)),
        ],
    };

    private static PlaytestSeatAssignment AssignmentOf(PlaytestDeck deck, int index) =>
        index == 0
            ? new PlaytestSeatAssignment(PlayerId(index), deck.Id, deck.Name, PlaytestSeatController.Human, null)
            : new PlaytestSeatAssignment(PlayerId(index), deck.Id, deck.Name, PlaytestSeatController.Ai, PlaytestTableVersions.AiPolicy);

    private static string PlayerId(int index) => "p" + (index + 1).ToString(CultureInfo.InvariantCulture);

    private ImmutableSortedDictionary<Guid, string> DeckFingerprints(ImmutableArray<PlaytestDeck> decks)
    {
        var fingerprints = ImmutableSortedDictionary.CreateBuilder<Guid, string>();
        foreach (var deck in decks)
        {
            fingerprints[deck.Id] = DeckFingerprint(deck);
        }

        return fingerprints.ToImmutable();
    }

    /// <summary>
    /// The session fingerprint. Its deck fingerprints are a list in seat order (<c>p1</c>, then
    /// the opponents in request order), so the same four decks at different seats give a
    /// different session fingerprint.
    /// </summary>
    private static string SessionFingerprint(
        string seed,
        SnapshotBundle bundle,
        ImmutableArray<PlaytestDeck> decksInSeatOrder,
        ImmutableSortedDictionary<Guid, string> deckFingerprints) =>
        CanonicalHash.Compute(
            PlaytestFingerprints.SessionTag,
            RulesValue.Map(
                (PlaytestFingerprints.Seed, seed),
                (PlaytestFingerprints.PolicySettings, RulesValue.EmptyMap),
                (PlaytestFingerprints.AiPolicyVersion, PlaytestTableVersions.AiPolicy),
                (PlaytestFingerprints.SnapshotDigest, bundle.Digest()),
                (PlaytestFingerprints.DeckFingerprints, RulesValue.List(
                    decksInSeatOrder.Select(deck => (RulesValue)deckFingerprints[deck.Id])))));

    private static RulesValue CommanderRow(PlaytestDeckCommander commander) => RulesValue.Map(
        (PlaytestFingerprints.OracleCardId, Text(commander.OracleCardId)),
        (PlaytestFingerprints.CatalogPrintId, PrintText(commander.CatalogPrintId)),
        (PlaytestFingerprints.Position, (long)commander.Position),
        (PlaytestFingerprints.Role, commander.Role));

    private static RulesValue EntryRow(PlaytestDeckEntry entry) => RulesValue.Map(
        (PlaytestFingerprints.OracleCardId, Text(entry.OracleCardId)),
        (PlaytestFingerprints.CatalogPrintId, PrintText(entry.CatalogPrintId)),
        (PlaytestFingerprints.Quantity, (long)entry.Quantity));

    private static RulesValue PrintText(Guid? printId) => printId is { } id ? Text(id) : RulesValue.Null;

    private static string Text(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    private static string Text(Guid? id) => id is { } present ? Text(present) : "";

    private static string Folded(string? name) => TextCaseMapping.Downcase(name ?? "");

    private static ImmutableArray<T> OrEmpty<T>(ImmutableArray<T> values) => values.IsDefault ? [] : values;
}
