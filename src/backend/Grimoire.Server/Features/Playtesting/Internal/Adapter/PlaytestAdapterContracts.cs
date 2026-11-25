using System.Collections.Immutable;
using System.Text;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Features.Playtesting.Internal.Adapter;

/// <summary>
/// One deck as the playtester reads it: what the adapter builds a seat from and what the
/// deck fingerprint covers. Mapped from the Decks construction reader; card names come from
/// the catalog facts and only order rows.
/// </summary>
/// <param name="Id">The deck identifier.</param>
/// <param name="Name">The deck name.</param>
/// <param name="Format">The format token.</param>
/// <param name="UpdatedAt">When the deck's metadata last changed, in UTC at whole seconds.</param>
/// <param name="Commanders">The commander designations, in any order.</param>
/// <param name="Mainboard">The mainboard entries with a positive quantity, in any order.</param>
internal sealed record PlaytestDeck(
    Guid Id,
    string Name,
    string Format,
    DateTimeOffset UpdatedAt,
    ImmutableArray<PlaytestDeckCommander> Commanders,
    ImmutableArray<PlaytestDeckEntry> Mainboard);

/// <summary>One commander designation.</summary>
/// <param name="Id">The designation row identifier.</param>
/// <param name="Position">The position in the command zone.</param>
/// <param name="Role">The role token.</param>
/// <param name="DesignationId">The stable designation identifier.</param>
/// <param name="OracleCardId">The Oracle card.</param>
/// <param name="CatalogPrintId">The exact print preference, or null.</param>
/// <param name="InsertedAt">When the designation was made, in UTC at whole seconds.</param>
/// <param name="Name">The Oracle card's name, or null when the catalog lacks the card.</param>
internal sealed record PlaytestDeckCommander(
    Guid Id,
    int Position,
    string Role,
    Guid DesignationId,
    Guid OracleCardId,
    Guid? CatalogPrintId,
    DateTimeOffset InsertedAt,
    string? Name);

/// <summary>One mainboard entry.</summary>
/// <param name="Id">The entry identifier.</param>
/// <param name="OracleCardId">The Oracle card.</param>
/// <param name="CatalogPrintId">The exact print preference, or null.</param>
/// <param name="Quantity">The quantity, at least 1.</param>
/// <param name="Name">The Oracle card's name, or null when the catalog lacks the card.</param>
internal sealed record PlaytestDeckEntry(
    Guid Id,
    Guid OracleCardId,
    Guid? CatalogPrintId,
    int Quantity,
    string? Name);

/// <summary>Who controls a seat.</summary>
internal enum PlaytestSeatController
{
    Human,
    Ai
}

/// <summary>Which deck sits at which seat.</summary>
/// <param name="PlayerId">The seat: <c>p1</c> is the human deck, <c>p2</c> to <c>p4</c> the opponents in request order.</param>
/// <param name="DeckId">The deck.</param>
/// <param name="DeckName">The deck name.</param>
/// <param name="Controller">The human seat or an AI seat.</param>
/// <param name="AiPolicyVersion">The AI policy version of an AI seat; null for the human seat.</param>
internal sealed record PlaytestSeatAssignment(
    string PlayerId,
    Guid DeckId,
    string DeckName,
    PlaytestSeatController Controller,
    string? AiPolicyVersion);

/// <summary>Everything one table is built from, loaded once.</summary>
/// <param name="HumanDeck">The route's deck.</param>
/// <param name="OpponentDecks">The three opponents, in request order.</param>
/// <param name="CardFacts">The catalog facts of the four decks' Oracle cards, by Oracle card; a missing card has no snapshot.</param>
/// <param name="Ruleset">The latest completed ruleset, or null.</param>
/// <param name="Banlist">The latest completed Commander banlist with its entries, or null.</param>
/// <param name="Seed">The game seed.</param>
internal sealed record PlaytestTableInput(
    PlaytestDeck HumanDeck,
    ImmutableArray<PlaytestDeck> OpponentDecks,
    IReadOnlyDictionary<Guid, DeckCatalogCardFacts> CardFacts,
    RulesetManifest? Ruleset,
    BanlistManifest? Banlist,
    string Seed);

/// <summary>The immutable inputs of one session.</summary>
/// <param name="Bundle">The snapshot bundle.</param>
/// <param name="Seats">The four engine seats, <c>p1</c> first.</param>
/// <param name="Assignments">The four seat assignments, <c>p1</c> first.</param>
/// <param name="DeckFingerprints">The deck fingerprint of each of the four decks.</param>
/// <param name="SessionFingerprint">The session fingerprint.</param>
/// <param name="Seed">The game seed.</param>
/// <param name="AiPolicyVersion">The AI policy version.</param>
internal sealed record PlaytestTable(
    SnapshotBundle Bundle,
    ImmutableArray<Seat> Seats,
    ImmutableArray<PlaytestSeatAssignment> Assignments,
    ImmutableSortedDictionary<Guid, string> DeckFingerprints,
    string SessionFingerprint,
    string Seed,
    string AiPolicyVersion)
{
    /// <summary>Prints only the AI policy version: never the seed, the decks, or the bundle.</summary>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("AiPolicyVersion = ").Append(AiPolicyVersion);
        return true;
    }
}

/// <summary>The fixed versions and seat values of a table.</summary>
internal static class PlaytestTableVersions
{
    public const string AiPolicy = "playtester-ai-policy-v1";
    public const string Capabilities = "initial-capabilities-v1";
    public const string Catalog = "deck-playtest-catalog-v1";
    public const string Format = "commander";
    public const string HumanPlayerId = "p1";
    public const long StartingLife = 40;
}

/// <summary>
/// The domain tags and map member names of the two fingerprints, each computed with
/// <c>CanonicalHash.Compute</c> over one <c>RulesValue</c> map.
/// </summary>
internal static class PlaytestFingerprints
{
    /// <summary>The deck fingerprint's tag.</summary>
    public const string DeckTag = "playtest-deck";

    /// <summary>The session fingerprint's tag.</summary>
    public const string SessionTag = "playtest-session";

    /// <summary>The coverage command's derived-seed tag.</summary>
    public const string CoverageSeedTag = "playtest-coverage-seed";

    // Deck fingerprint members.
    public const string DeckId = "deck_id";
    public const string Format = "format";
    public const string UpdatedAt = "updated_at";
    public const string Commanders = "commanders";
    public const string Mainboard = "mainboard";
    public const string OracleCardId = "oracle_card_id";
    public const string CatalogPrintId = "catalog_print_id";
    public const string Position = "position";
    public const string Role = "role";
    public const string Quantity = "quantity";

    // Session fingerprint members.
    public const string Seed = "seed";
    public const string PolicySettings = "policy_settings";
    public const string AiPolicyVersion = "ai_policy_version";
    public const string SnapshotDigest = "snapshot_digest";
    public const string DeckFingerprints = "deck_fingerprints";
}

/// <summary>Builds tables and deck fingerprints. Pure: it reads nothing.</summary>
internal interface IPlaytestAdapter
{
    /// <summary>The bundle, seats, fingerprints, and assignments of one table.</summary>
    PlaytestTable Build(PlaytestTableInput input);

    /// <summary>
    /// The deck fingerprint: the deck identifier, format, <c>updated_at</c> as second-precision
    /// ISO 8601 text, the ordered commanders, and the ordered positive-quantity mainboard.
    /// </summary>
    string DeckFingerprint(PlaytestDeck deck);

    /// <summary>
    /// The library facts of one catalog facts record: the one Playtesting mapping, which
    /// <see cref="Build"/> uses for the bundle and readiness uses for the explicit-input
    /// validation form. Its member-completeness and Decks-equality tests live with it.
    /// </summary>
    CatalogCardFacts MapFacts(DeckCatalogCardFacts facts);
}
