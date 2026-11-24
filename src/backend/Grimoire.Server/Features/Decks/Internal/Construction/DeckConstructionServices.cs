using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;

namespace Grimoire.Server.Features.Decks.Internal.Construction;

/// <summary>A create request, as the transport received it.</summary>
/// <param name="Name">The name; required.</param>
/// <param name="Format">The format token, or null for <see cref="DeckConstructionTokens.DefaultFormat"/>.</param>
/// <param name="Notes">The notes, or null for none.</param>
/// <param name="ImportText">
/// Create-time import text, or null. Null, empty, or whitespace-only text creates the deck
/// alone.
/// </param>
internal sealed record DeckCreateRequest(string? Name, string? Format, string? Notes, string? ImportText);

/// <summary>
/// A metadata update. A null member keeps its stored value; notes that are empty or
/// whitespace-only clear the stored notes.
/// </summary>
internal sealed record DeckMetadataChange(string? Name, string? Format, string? Notes);

/// <summary>An add-or-replace of the entry keyed by section, Oracle card, and exact print.</summary>
/// <param name="Section">The section token, one of <see cref="DeckConstructionTokens.EntrySections"/>.</param>
/// <param name="OracleCardId">The Oracle card.</param>
/// <param name="CatalogPrintId">The exact print preference, or null for none.</param>
/// <param name="Quantity">The quantity to store, as received; the service checks its range.</param>
internal sealed record DeckEntryPut(string? Section, Guid OracleCardId, Guid? CatalogPrintId, long Quantity);

/// <summary>A commander designation.</summary>
/// <param name="OracleCardId">The Oracle card to designate.</param>
/// <param name="CatalogPrintId">The exact print preference, or null for none.</param>
/// <param name="Role">
/// The role token, one of <see cref="DeckConstructionTokens.CommanderRoles"/>, or null for
/// <see cref="DeckConstructionTokens.DefaultCommanderRole"/>.
/// </param>
internal sealed record DeckCommanderDesignation(Guid OracleCardId, Guid? CatalogPrintId, string? Role);

/// <summary>
/// The outcome of one construction operation, which the transport maps to its answer. Each
/// method of <see cref="IDeckConstructionService"/> names the cases it returns.
/// </summary>
internal abstract record DeckConstructionOutcome
{
    private DeckConstructionOutcome()
    {
    }

    /// <summary>The mutation committed; the workspace was read after the commit (<c>200</c>).</summary>
    public sealed record Succeeded(DeckWorkspace Workspace) : DeckConstructionOutcome;

    /// <summary>The deck was created; the workspace was read after the commit (<c>201</c>).</summary>
    public sealed record Created(DeckWorkspace Workspace) : DeckConstructionOutcome;

    /// <summary>The deck and its entries and commanders were deleted (<c>204</c>).</summary>
    public sealed record Deleted : DeckConstructionOutcome;

    /// <summary>
    /// The deck does not exist or belongs to another owner, indistinguishably (<c>404</c>
    /// <c>deck-not-found</c>). Nothing changed.
    /// </summary>
    public sealed record NotFound : DeckConstructionOutcome;

    /// <summary>
    /// The deck is the owner's, but the entry or commander identifier is malformed or names no
    /// row of that deck (<c>404</c> <c>deck-item-not-found</c>). Nothing changed.
    /// </summary>
    public sealed record ItemNotFound : DeckConstructionOutcome;

    /// <summary>
    /// Field errors keyed by <see cref="DeckRequestFields"/>, each with its messages
    /// (<c>400</c> validation). Nothing changed.
    /// </summary>
    public sealed record Invalid(IReadOnlyDictionary<string, IReadOnlyList<string>> Errors) : DeckConstructionOutcome;

    /// <summary>
    /// A manual mutation deadlocked, was retried once, and deadlocked again (<c>409</c>
    /// <c>deck-conflict</c>). Nothing changed.
    /// </summary>
    public sealed record Conflict : DeckConstructionOutcome;

    /// <summary>
    /// The create-time import text previewed incomplete (<c>422</c>
    /// <c>deck-import-incomplete</c>, the preview as an extension member). The create rolled
    /// back; no deck row exists.
    /// </summary>
    public sealed record ImportIncomplete(DeckImportPreview Preview) : DeckConstructionOutcome;

    /// <summary>
    /// A create-with-import found a referenced catalog row gone, hit a foreign-key violation,
    /// or deadlocked twice (<c>409</c> <c>deck-import-stale</c>). The create rolled back.
    /// </summary>
    public sealed record ImportStale : DeckConstructionOutcome;
}

/// <summary>
/// Reads the owner's decks for the browser. The caller has passed the deck availability gate
/// and passes its own current user's identifier; every statement is scoped to that owner.
/// Reads take no lock.
/// </summary>
internal interface IDeckWorkspaceReader
{
    /// <summary>
    /// The owner's decks, by <c>updated_at</c> descending, then <c>inserted_at</c>
    /// descending, then PostgreSQL <c>lower(name)</c> ascending, then identifier ascending.
    /// </summary>
    Task<IReadOnlyList<DeckSummary>> ListAsync(Guid ownerId, CancellationToken cancellationToken);

    /// <summary>
    /// One owned deck's workspace, or null when the deck does not exist or belongs to another
    /// owner. The deck, its entries (with <c>inserted_at</c>), its commanders, and the content
    /// fingerprint come from one read-only <c>REPEATABLE READ</c> transaction, so the
    /// fingerprint always matches the rows. Then <see cref="Reporting.IDeckReportService"/>
    /// runs once, and its one catalog card read supplies both the report and every entry's
    /// and commander's presentation.
    /// </summary>
    Task<DeckWorkspace?> ReadAsync(Guid ownerId, Guid deckId, CancellationToken cancellationToken);
}

/// <summary>
/// Deck creation, metadata, entry, and commander mutations for the browser.
/// <para>
/// <b>Caller.</b> The transport has passed the deck availability gate, parsed the deck
/// identifier (a malformed one answers <c>deck-not-found</c> without calling), and checked
/// request syntax. It passes its own current user's identifier; the service trusts it.
/// </para>
/// <para>
/// <b>Order and locks.</b> Each mutation of an existing deck runs in one
/// <c>READ COMMITTED</c> transaction that first runs
/// <c>SELECT … FROM decks WHERE id = @deck AND user_id = @owner FOR UPDATE</c> and answers
/// <see cref="DeckConstructionOutcome.NotFound"/> when it returns nothing. Only then does it
/// read children, check the item identifier, and validate values, in that order. A mutation
/// that writes a catalog reference column (an entry put, a commander designation, a
/// create-with-import) then takes
/// <see cref="Catalog.Contracts.ICatalogImportResolver.LockReferencesAsync"/> on its own
/// transaction for every Oracle card and print it will reference and every one the deck's
/// current entries and commanders reference, and only then deletes, then inserts and
/// updates. A mutation that writes no catalog reference column (a metadata update, a deck
/// deletion, a quantity change, an entry or commander removal) takes only the deck lock. No
/// mutation takes a table-level lock on <c>deck_entries</c> or <c>deck_commanders</c>.
/// </para>
/// <para>
/// <b>Catalog checks for a manual mutation.</b> An entry put or a commander designation looks
/// its Oracle card and print up through <see cref="Catalog.Contracts.ICatalogDeckCards"/>
/// before its transaction opens, but applies the result only in the value-validation step,
/// after the deck lock has confirmed ownership, so <see cref="DeckConstructionOutcome.NotFound"/>
/// and <see cref="DeckConstructionOutcome.ItemNotFound"/> still come first. An Oracle card or
/// print the catalog does not hold, or a print of another Oracle card, is then
/// <see cref="DeckConstructionOutcome.Invalid"/>. The
/// catalog locks inside the transaction still confirm the rows exist; a row they report
/// missing (a catalog refresh removed it in between) rolls back and answers
/// <see cref="DeckConstructionOutcome.Conflict"/>.
/// </para>
/// <para>
/// <b>Deadlocks.</b> A <c>40P01</c> in any attempt rolls back and retries the whole mutation
/// once in a new transaction, from the deck lock (a create retries from its insert). A second
/// one writes nothing and answers <see cref="DeckConstructionOutcome.Conflict"/> (or
/// <see cref="DeckConstructionOutcome.ImportStale"/> for a create-with-import). The frozen
/// construction deadlock event fires once, after the retry, and only when the retry ends
/// <c>committed</c>, <c>stale</c>, or <c>conflict</c>; a retry that ends any other way (not
/// found, item not found, invalid, incomplete, or an exception) emits no retry event.
/// </para>
/// <para>
/// <b>Writes.</b> Every <c>inserted_at</c> and <c>updated_at</c> comes from the injected
/// <see cref="TimeProvider"/>, truncated to whole seconds before writing. <c>decks.updated_at</c>
/// changes only when a metadata update changes a stored value. Name and notes are trimmed;
/// their limits (120 and 1,000) count grapheme clusters (<c>StringInfo</c> text elements).
/// Format and role tokens compare exactly (ordinal, case-sensitive).
/// </para>
/// <para>
/// <b>Answers.</b> After commit the service emits its frozen construction event and reads the
/// workspace through <see cref="IDeckWorkspaceReader.ReadAsync"/>; a deck deleted between the
/// commit and that read answers <see cref="DeckConstructionOutcome.NotFound"/>. Invalid,
/// not-found, and conflict outcomes write nothing and emit no created, updated, deleted,
/// entry, or commander event.
/// </para>
/// </summary>
internal interface IDeckConstructionService
{
    /// <summary>
    /// Creates a deck. Returns <see cref="DeckConstructionOutcome.Created"/>,
    /// <see cref="DeckConstructionOutcome.Invalid"/> (<c>name</c> blank or too long,
    /// <c>format</c> not a token, <c>notes</c> too long; checked before any write and before
    /// the import text), <see cref="DeckConstructionOutcome.Conflict"/> (a create without
    /// import text that deadlocked twice), <see cref="DeckConstructionOutcome.ImportIncomplete"/>,
    /// or <see cref="DeckConstructionOutcome.ImportStale"/>.
    /// <para>
    /// With import text, one transaction inserts the deck, locks it, builds a
    /// <see cref="DeckImportMode.ReplaceAll"/> preview from the text's UTF-8 bytes on that
    /// transaction, and requires it complete (else rolls back with the preview); then it takes
    /// the catalog locks (a missing row rolls back as stale) and writes the grouped import.
    /// A <c>23503</c> rolls back as stale. It emits the deck-created event with
    /// <c>withImport</c>, and the import previewed, applied, stale, or incomplete events with
    /// source and operation <c>create</c>.
    /// </para>
    /// </summary>
    Task<DeckConstructionOutcome> CreateAsync(
        Guid ownerId,
        DeckCreateRequest request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Updates name, format, or notes. Returns <see cref="DeckConstructionOutcome.Succeeded"/>,
    /// <see cref="DeckConstructionOutcome.NotFound"/>,
    /// <see cref="DeckConstructionOutcome.Invalid"/> (<c>name</c>, <c>format</c>, <c>notes</c>),
    /// or <see cref="DeckConstructionOutcome.Conflict"/>. A change that leaves every stored
    /// value as it was writes nothing, emits nothing, and still succeeds. A format change
    /// never touches entries or commanders.
    /// </summary>
    Task<DeckConstructionOutcome> UpdateMetadataAsync(
        Guid ownerId,
        Guid deckId,
        DeckMetadataChange change,
        CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the deck; its entries and commanders go by cascade. Returns
    /// <see cref="DeckConstructionOutcome.Deleted"/>,
    /// <see cref="DeckConstructionOutcome.NotFound"/>, or
    /// <see cref="DeckConstructionOutcome.Conflict"/>.
    /// </summary>
    Task<DeckConstructionOutcome> DeleteAsync(Guid ownerId, Guid deckId, CancellationToken cancellationToken);

    /// <summary>
    /// Adds the entry for (section, Oracle card, exact print), or replaces its quantity,
    /// through the matching partial-index <c>ON CONFLICT</c>. Returns
    /// <see cref="DeckConstructionOutcome.Succeeded"/>,
    /// <see cref="DeckConstructionOutcome.NotFound"/>,
    /// <see cref="DeckConstructionOutcome.Invalid"/>, or
    /// <see cref="DeckConstructionOutcome.Conflict"/> (a second deadlock, a catalog lock that
    /// found a row gone, or a catalog that became unreadable after the availability gate). Invalid keys: <c>section</c> (not an entry section), <c>quantity</c>
    /// (outside 1 to 2,147,483,647; a zero quantity removes an entry only through
    /// <see cref="SetEntryQuantityAsync"/>), <c>oracleCardId</c> (the card is designated as a
    /// commander in this deck, or the catalog does not hold it), and <c>catalogPrintId</c> (the
    /// catalog does not hold the print, or it belongs to another Oracle card).
    /// </summary>
    Task<DeckConstructionOutcome> PutEntryAsync(
        Guid ownerId,
        Guid deckId,
        DeckEntryPut entry,
        CancellationToken cancellationToken);

    /// <summary>
    /// Sets an entry's quantity; zero removes the entry. Returns
    /// <see cref="DeckConstructionOutcome.Succeeded"/>,
    /// <see cref="DeckConstructionOutcome.NotFound"/>,
    /// <see cref="DeckConstructionOutcome.ItemNotFound"/>,
    /// <see cref="DeckConstructionOutcome.Invalid"/> (<c>quantity</c> outside 0 to
    /// 2,147,483,647), or <see cref="DeckConstructionOutcome.Conflict"/>. It writes no
    /// catalog reference column, so it takes only the deck lock.
    /// </summary>
    /// <param name="entryId">The entry identifier, or null when the route value is not a GUID.</param>
    Task<DeckConstructionOutcome> SetEntryQuantityAsync(
        Guid ownerId,
        Guid deckId,
        Guid? entryId,
        long quantity,
        CancellationToken cancellationToken);

    /// <summary>
    /// Removes an entry. It writes no catalog reference column, so it takes only the deck
    /// lock. Returns <see cref="DeckConstructionOutcome.Succeeded"/>,
    /// <see cref="DeckConstructionOutcome.NotFound"/>,
    /// <see cref="DeckConstructionOutcome.ItemNotFound"/>, or
    /// <see cref="DeckConstructionOutcome.Conflict"/>.
    /// </summary>
    /// <param name="entryId">The entry identifier, or null when the route value is not a GUID.</param>
    Task<DeckConstructionOutcome> RemoveEntryAsync(
        Guid ownerId,
        Guid deckId,
        Guid? entryId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Designates a commander at the next position (the deck's highest position plus one, or
    /// zero), with a new row and designation identifier, and deletes every entry of that
    /// Oracle card in the deck in the same transaction. The deck's format is not checked;
    /// Commander validation reports it. Returns
    /// <see cref="DeckConstructionOutcome.Succeeded"/>,
    /// <see cref="DeckConstructionOutcome.NotFound"/>,
    /// <see cref="DeckConstructionOutcome.Invalid"/>, or
    /// <see cref="DeckConstructionOutcome.Conflict"/> (a second deadlock, a catalog lock that
    /// found a row gone, or a catalog that became unreadable after the availability gate). Invalid keys: <c>role</c> (not a role token), <c>oracleCardId</c>
    /// (already designated in this deck, or the catalog does not hold it), and
    /// <c>catalogPrintId</c> (the catalog does not hold the print, or it is another Oracle
    /// card's).
    /// </summary>
    Task<DeckConstructionOutcome> DesignateCommanderAsync(
        Guid ownerId,
        Guid deckId,
        DeckCommanderDesignation designation,
        CancellationToken cancellationToken);

    /// <summary>
    /// Removes a commander designation without creating an entry or renumbering positions. It
    /// writes no catalog reference column, so it takes only the deck lock. Returns <see cref="DeckConstructionOutcome.Succeeded"/>,
    /// <see cref="DeckConstructionOutcome.NotFound"/>,
    /// <see cref="DeckConstructionOutcome.ItemNotFound"/>, or
    /// <see cref="DeckConstructionOutcome.Conflict"/>.
    /// </summary>
    /// <param name="commanderId">
    /// The designation row identifier, or null when the route value is not a GUID.
    /// </param>
    Task<DeckConstructionOutcome> RemoveCommanderAsync(
        Guid ownerId,
        Guid deckId,
        Guid? commanderId,
        CancellationToken cancellationToken);
}
