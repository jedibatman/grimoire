using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Internal.Reporting;

namespace Grimoire.Server.Features.Decks.Internal.Construction;

/// <summary>
/// One owned deck as the browser works on it. The transport writes it as
/// <c>{deck, deckFingerprint, catalogState, entries, commanders, report}</c>. Every
/// construction mutation answers it, read after the mutation committed, so the browser cache
/// is set from the response.
/// </summary>
/// <param name="Deck">The deck's metadata.</param>
/// <param name="DeckFingerprint">
/// The deck content fingerprint of <paramref name="Entries"/> and
/// <paramref name="Commanders"/>, equal to the construction reader's fingerprint for the same
/// rows and to the one an import preview captures.
/// </param>
/// <param name="CatalogState">
/// The outcome of the workspace's one catalog card read:
/// <see cref="CatalogState.Available"/> when the cards were read, otherwise
/// the <see cref="CatalogState.Absent"/> or <see cref="CatalogState.Incompatible"/> state
/// <see cref="ICatalogDeckCards"/> answered. It is never
/// <see cref="CatalogState.NotReady"/>: catalog import readiness gates neither the card read
/// nor the workspace.
/// </param>
/// <param name="Entries">
/// The entries, by section priority (mainboard, sideboard, maybeboard), then
/// <c>inserted_at</c> ascending, then entry identifier in PostgreSQL <c>uuid</c> order.
/// </param>
/// <param name="Commanders">The commander designations, by position ascending.</param>
/// <param name="Report">
/// The ownership, value, and composition report over the entries (commanders excluded, and
/// entries whose Oracle card the catalog read no longer holds left out), or null when
/// <paramref name="CatalogState"/> is not available.
/// </param>
internal sealed record DeckWorkspace(
    DeckWorkspaceDeck Deck,
    string DeckFingerprint,
    CatalogState CatalogState,
    IReadOnlyList<DeckWorkspaceEntry> Entries,
    IReadOnlyList<DeckWorkspaceCommander> Commanders,
    DeckReport? Report);

/// <summary>A deck's metadata.</summary>
/// <param name="Id">The deck identifier.</param>
/// <param name="Name">The trimmed name.</param>
/// <param name="Format">One of <see cref="DeckConstructionTokens.Formats"/>.</param>
/// <param name="Notes">The trimmed notes, or null when the deck has none.</param>
/// <param name="InsertedAt">When the deck was created, in UTC at whole seconds.</param>
/// <param name="UpdatedAt">When the deck's metadata last changed, in UTC at whole seconds.</param>
internal sealed record DeckWorkspaceDeck(
    Guid Id,
    string Name,
    string Format,
    string? Notes,
    DateTimeOffset InsertedAt,
    DateTimeOffset UpdatedAt);

/// <summary>One entry with its card presentation.</summary>
/// <param name="Id">The entry identifier; the report's entry rows carry the same identifier.</param>
/// <param name="Section">
/// <see cref="DeckSection.Mainboard"/>, <see cref="DeckSection.Sideboard"/>, or
/// <see cref="DeckSection.Maybeboard"/>; never <see cref="DeckSection.Commander"/>.
/// </param>
/// <param name="OracleCardId">The Oracle card.</param>
/// <param name="CatalogPrintId">The exact print preference, or null for none.</param>
/// <param name="Quantity">The quantity, at least 1.</param>
/// <param name="Card">
/// The card's presentation, with the entry's exact print as its display print when the
/// catalog read holds it and otherwise the Oracle card's featured print; null when the
/// catalog cards could not be read or the read no longer holds the Oracle card (such an
/// entry also has no report row and counts in no report total).
/// </param>
internal sealed record DeckWorkspaceEntry(
    Guid Id,
    DeckSection Section,
    Guid OracleCardId,
    Guid? CatalogPrintId,
    int Quantity,
    DeckWorkspaceCard? Card);

/// <summary>One commander designation with its card presentation.</summary>
/// <param name="Id">The designation row identifier, which the remove operation addresses.</param>
/// <param name="Position">The nonnegative position; removals leave gaps, nothing renumbers.</param>
/// <param name="Role">One of <see cref="DeckConstructionTokens.CommanderRoles"/>.</param>
/// <param name="DesignationId">The stable designation identifier.</param>
/// <param name="OracleCardId">The Oracle card.</param>
/// <param name="CatalogPrintId">The exact print preference, or null for none.</param>
/// <param name="Card">
/// The card's presentation, with the designation's exact print as its display print when the
/// catalog read holds it and otherwise the featured print; null when the catalog cards could
/// not be read or the read no longer holds the Oracle card.
/// </param>
internal sealed record DeckWorkspaceCommander(
    Guid Id,
    int Position,
    string Role,
    Guid DesignationId,
    Guid OracleCardId,
    Guid? CatalogPrintId,
    DeckWorkspaceCard? Card);

/// <summary>
/// A card as the workspace shows it, taken from one <see cref="DeckCatalogCard"/> and, for
/// an exact print preference, one <see cref="DeckCatalogPrint"/> of the same read.
/// </summary>
/// <param name="Name">The Oracle card name.</param>
/// <param name="Layout">The stored layout token, if any.</param>
/// <param name="ManaCost">The single-face mana cost as stored (the facts' payload mana cost), if any.</param>
/// <param name="TypeLine">The single-face type line as stored (the facts' payload type line), if any.</param>
/// <param name="ManaValue">The stored mana value, if any.</param>
/// <param name="ColorIdentity">The stored color identity, or null when the catalog stores none.</param>
/// <param name="Faces">
/// Each face of a multi-face card, in stored order, with the payload name, mana cost, and
/// type line standing in for a face member that is null; empty for a single-face card.
/// </param>
/// <param name="DisplayPrint">The display print, or null when there is none.</param>
internal sealed record DeckWorkspaceCard(
    string Name,
    string? Layout,
    string? ManaCost,
    string? TypeLine,
    decimal? ManaValue,
    IReadOnlyList<string>? ColorIdentity,
    IReadOnlyList<DeckWorkspaceCardFace> Faces,
    DeckCatalogPrint? DisplayPrint);

/// <summary>One face of a multi-face card.</summary>
internal sealed record DeckWorkspaceCardFace(string? Name, string? ManaCost, string? TypeLine);
