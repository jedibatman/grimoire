namespace Grimoire.Server.Features.Decks.Contracts;

/// <summary>
/// One owned deck's construction: its metadata, its content fingerprint, its entries, and
/// its commander designations.
/// </summary>
/// <param name="Id">The deck identifier.</param>
/// <param name="Name">The deck name.</param>
/// <param name="Format">The format token, for example <c>commander</c>.</param>
/// <param name="InsertedAt">When the deck was created, in UTC at whole seconds.</param>
/// <param name="UpdatedAt">When the deck's metadata last changed, in UTC at whole seconds.</param>
/// <param name="ContentFingerprint">
/// The opaque content fingerprint: SHA-256 over the canonical text of the sorted entry
/// tuples (section, Oracle card, exact print, quantity) and the sorted commander tuples
/// (position, role, Oracle card, exact print, designation identifier).
/// </param>
/// <param name="Entries">The deck's entries, in no promised order; a caller that needs one sorts them.</param>
/// <param name="Commanders">The deck's commander designations, ordered by position.</param>
public sealed record DeckConstruction(
    Guid Id,
    string Name,
    string Format,
    DateTimeOffset InsertedAt,
    DateTimeOffset UpdatedAt,
    string ContentFingerprint,
    IReadOnlyList<DeckConstructionEntry> Entries,
    IReadOnlyList<DeckConstructionCommander> Commanders);

/// <summary>One deck entry.</summary>
/// <param name="Id">The entry identifier.</param>
/// <param name="Section">The section token: <c>mainboard</c>, <c>sideboard</c>, or <c>maybeboard</c>.</param>
/// <param name="OracleCardId">The Oracle card.</param>
/// <param name="CatalogPrintId">The exact print preference, or null for none.</param>
/// <param name="Quantity">The quantity, at least 1.</param>
public sealed record DeckConstructionEntry(
    Guid Id,
    string Section,
    Guid OracleCardId,
    Guid? CatalogPrintId,
    int Quantity);

/// <summary>One commander designation, stored apart from the entries.</summary>
/// <param name="Id">The designation row identifier.</param>
/// <param name="Position">The nonnegative position in the command zone.</param>
/// <param name="Role">The role token: <c>commander</c>, <c>partner</c>, <c>background</c>, or <c>special</c>.</param>
/// <param name="DesignationId">The stable designation identifier.</param>
/// <param name="OracleCardId">The Oracle card.</param>
/// <param name="CatalogPrintId">The exact print preference, or null for none.</param>
/// <param name="InsertedAt">When the designation was made, in UTC at whole seconds.</param>
public sealed record DeckConstructionCommander(
    Guid Id,
    int Position,
    string Role,
    Guid DesignationId,
    Guid OracleCardId,
    Guid? CatalogPrintId,
    DateTimeOffset InsertedAt);

/// <summary>One of the caller's decks, without its construction.</summary>
/// <param name="Id">The deck identifier.</param>
/// <param name="Name">The deck name.</param>
/// <param name="Format">The format token.</param>
/// <param name="InsertedAt">When the deck was created, in UTC at whole seconds.</param>
/// <param name="UpdatedAt">When the deck's metadata last changed, in UTC at whole seconds.</param>
public sealed record DeckSummary(
    Guid Id,
    string Name,
    string Format,
    DateTimeOffset InsertedAt,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Owner-scoped deck constructions for other features. The caller passes its own current
/// user's identifier; the contract trusts it and is never exposed on a transport. It only
/// reads.
/// </summary>
public interface IDeckConstructionReader
{
    /// <summary>
    /// The construction of one deck the owner owns. The available value is null when the
    /// deck does not exist or belongs to another owner; the two are indistinguishable.
    /// </summary>
    Task<DecksResult<DeckConstruction?>> ReadAsync(Guid ownerId, Guid deckId, CancellationToken cancellationToken);

    /// <summary>
    /// The owner's Commander-format decks, ordered by PostgreSQL <c>lower(name)</c> and then
    /// <c>inserted_at</c>, both ascending. The caller drops any deck it does not want.
    /// </summary>
    Task<DecksResult<IReadOnlyList<DeckSummary>>> ListCommanderDecksAsync(
        Guid ownerId,
        CancellationToken cancellationToken);
}
