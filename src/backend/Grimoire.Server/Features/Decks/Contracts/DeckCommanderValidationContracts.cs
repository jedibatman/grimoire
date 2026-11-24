using Grimoire.GameRules.Snapshots;

namespace Grimoire.Server.Features.Decks.Contracts;

/// <summary>Whether a Commander validation report found any error.</summary>
public enum DeckCommanderValidationStatus
{
    /// <summary>No error; warnings alone never make a report invalid.</summary>
    Valid,

    /// <summary>At least one construction, legality, color, or resolved ban error.</summary>
    Invalid
}

/// <summary>
/// One error or warning. <see cref="Code"/> is one of <see cref="DeckCommanderValidationCodes"/>,
/// and <see cref="Message"/> is the sentence shown for it. Each code sets only the detail
/// members it describes; the others stay null.
/// </summary>
public sealed record DeckCommanderValidationIssue
{
    public required string Code { get; init; }

    public required string Message { get; init; }

    /// <summary>The card the issue is about.</summary>
    public Guid? OracleCardId { get; init; }

    /// <summary>The card's name, for a singleton violation.</summary>
    public string? Name { get; init; }

    /// <summary>The entry section token, for a commander that is also an entry.</summary>
    public string? Section { get; init; }

    /// <summary>The entry or grouped quantity.</summary>
    public long? Quantity { get; init; }

    /// <summary>The deck format token, for a deck that is not a Commander deck.</summary>
    public string? Format { get; init; }

    /// <summary>The commander count, for more than two commanders.</summary>
    public int? CommanderCount { get; init; }

    /// <summary>The two commanders' role tokens, for an unsupported pair.</summary>
    public IReadOnlyList<string>? Roles { get; init; }

    /// <summary>The playable quantity, for a deck that is not 100 cards.</summary>
    public long? TotalPlayableQuantity { get; init; }

    /// <summary>The sideboard quantity, for a nonempty sideboard.</summary>
    public long? SideboardQuantity { get; init; }

    /// <summary>The colors outside the commanders' color identity, in WUBRG order.</summary>
    public IReadOnlyList<string>? Colors { get; init; }

    /// <summary>The card's Commander legality status, for a legality violation.</summary>
    public string? Legality { get; init; }

    /// <summary>The banlist snapshot, for a resolved ban.</summary>
    public Guid? BanlistSnapshotId { get; init; }

    /// <summary>The unresolved or ambiguous banlist entry count.</summary>
    public int? Count { get; init; }

    /// <summary>The capability bundle's unsupported reasons, for an unsupported card.</summary>
    public IReadOnlyList<string>? Reasons { get; init; }
}

/// <summary>The counts and inputs a report was built from.</summary>
/// <param name="CommanderCount">The number of commander designations.</param>
/// <param name="MainboardQuantity">The mainboard quantity.</param>
/// <param name="SideboardQuantity">The sideboard quantity.</param>
/// <param name="MaybeboardQuantity">The maybeboard quantity, which is not playable.</param>
/// <param name="TotalPlayableQuantity">The mainboard quantity plus one per commander.</param>
/// <param name="CombinedColorIdentity">The commanders' combined color identity, in WUBRG order.</param>
/// <param name="BanlistSnapshotId">The banlist snapshot checked, or null when none was.</param>
/// <param name="CapabilityBundleVersion">The capability bundle version the warnings come from.</param>
/// <param name="CatalogReady">Whether the catalog was Commander-ready.</param>
public sealed record DeckCommanderValidationFacts(
    int CommanderCount,
    long MainboardQuantity,
    long SideboardQuantity,
    long MaybeboardQuantity,
    long TotalPlayableQuantity,
    IReadOnlyList<string> CombinedColorIdentity,
    Guid? BanlistSnapshotId,
    string CapabilityBundleVersion,
    bool CatalogReady);

/// <summary>A Commander validation report for one deck.</summary>
/// <param name="Status">Valid when <paramref name="Errors"/> is empty.</param>
/// <param name="Errors">The errors, in check order.</param>
/// <param name="Warnings">The warnings, in check order.</param>
/// <param name="Facts">The counts and inputs the report was built from.</param>
public sealed record DeckCommanderValidationReport(
    DeckCommanderValidationStatus Status,
    IReadOnlyList<DeckCommanderValidationIssue> Errors,
    IReadOnlyList<DeckCommanderValidationIssue> Warnings,
    DeckCommanderValidationFacts Facts);

/// <summary>The error and warning codes of a Commander validation report.</summary>
public static class DeckCommanderValidationCodes
{
    public const string FormatNotCommander = "format_not_commander";
    public const string CommanderMissing = "commander_missing";
    public const string TooManyCommanders = "too_many_commanders";
    public const string CommanderPairNotSupported = "commander_pair_not_supported";
    public const string InvalidDeckSize = "invalid_deck_size";
    public const string SideboardNotAllowed = "sideboard_not_allowed";
    public const string CommanderInDeckEntries = "commander_in_deck_entries";
    public const string CommanderNotEligible = "commander_not_eligible";
    public const string CommanderCatalogMissing = "commander_catalog_missing";
    public const string SingletonViolation = "singleton_violation";
    public const string CatalogSnapshotMissing = "catalog_snapshot_missing";
    public const string ColorIdentityViolation = "color_identity_violation";
    public const string BasicLandColorViolation = "basic_land_color_violation";
    public const string CommanderLegalityViolation = "commander_legality_violation";
    public const string BanlistViolation = "banlist_violation";
    public const string CommanderLegalityUnavailable = "commander_legality_unavailable";
    public const string BanlistSnapshotMissing = "banlist_snapshot_missing";
    public const string BanlistUnresolvedEntries = "banlist_unresolved_entries";
    public const string UnsupportedCardCapabilities = "unsupported_card_capabilities";
    public const string CatalogReadinessUnverified = "catalog_readiness_unverified";
}

/// <summary>
/// Commander validation of one deck, in two forms that run the same checks and give the
/// same report for the same inputs. No transport exposes the report.
/// </summary>
public interface IDeckCommanderValidation
{
    /// <summary>
    /// The default form: reads the owner's deck construction, its card facts, the latest
    /// completed Commander banlist snapshot, and whether the catalog is Commander-ready, at
    /// call time, and validates them. The caller passes its own current user's identifier.
    /// The available value is null when the deck does not exist or belongs to another owner.
    /// When the catalog cannot be read at call time, the deck is validated with no card facts,
    /// so each card reports its catalog data as missing.
    /// </summary>
    Task<DecksResult<DeckCommanderValidationReport?>> ValidateAsync(
        Guid ownerId,
        Guid deckId,
        CancellationToken cancellationToken);

    /// <summary>
    /// The explicit-input form: validates the given inputs and reads nothing.
    /// </summary>
    /// <param name="construction">A construction from <see cref="IDeckConstructionReader"/>.</param>
    /// <param name="cardFacts">
    /// The card facts of the construction's Oracle cards, matched to construction rows by
    /// parsing each fact's Oracle card identifier as a <see cref="Guid"/>. A playable card
    /// with no facts here counts as missing catalog data; sideboard and maybeboard cards
    /// without facts produce no issue.
    /// </param>
    /// <param name="banlistSnapshot">
    /// A snapshot from <see cref="IDeckCommanderBanlistReader"/>, or null to check no
    /// card-specific ban and record the banlist-snapshot warning instead.
    /// </param>
    /// <param name="commanderReady">Whether the catalog is Commander-ready.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="construction"/> or <paramref name="cardFacts"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="cardFacts"/> holds a null record, or more than one record for one
    /// construction card.
    /// </exception>
    DeckCommanderValidationReport Validate(
        DeckConstruction construction,
        IReadOnlyCollection<CatalogCardFacts> cardFacts,
        DeckCommanderBanlistSnapshot? banlistSnapshot,
        bool commanderReady);
}
