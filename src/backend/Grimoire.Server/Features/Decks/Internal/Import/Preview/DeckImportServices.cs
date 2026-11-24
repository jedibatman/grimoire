using Grimoire.Server.Features.Decks.Internal.Construction;

namespace Grimoire.Server.Features.Decks.Internal.Import.Preview;

/// <summary>An apply of a client-held preview, as the transport received it.</summary>
/// <param name="Mode">The mode, already parsed from its token by the transport.</param>
/// <param name="Text">The preview's source text, resent unchanged; its UTF-8 bytes are parsed again.</param>
/// <param name="DeckFingerprint">The preview's deck content fingerprint.</param>
/// <param name="PreviewFingerprint">The preview's fingerprint.</param>
internal sealed record DeckImportApplyRequest(
    DeckImportMode Mode,
    string Text,
    string DeckFingerprint,
    string PreviewFingerprint);

/// <summary>The outcome of a preview, which the transport maps to its answer.</summary>
internal abstract record DeckImportPreviewOutcome
{
    private DeckImportPreviewOutcome()
    {
    }

    /// <summary>
    /// The preview, complete or not (<c>200</c>). An incomplete preview, including one for
    /// input over the 128,000-byte import limit or bytes that are not UTF-8, is a successful
    /// preview, never a failure.
    /// </summary>
    public sealed record Previewed(DeckImportPreview Preview) : DeckImportPreviewOutcome;

    /// <summary>The deck does not exist or belongs to another owner (<c>404</c> <c>deck-not-found</c>).</summary>
    public sealed record NotFound : DeckImportPreviewOutcome;
}

/// <summary>The outcome of an apply, which the transport maps to its answer.</summary>
internal abstract record DeckImportApplyOutcome
{
    private DeckImportApplyOutcome()
    {
    }

    /// <summary>
    /// The mode committed in one transaction (<c>200</c>, written as
    /// <c>{workspace, mutationSummary}</c>). <see cref="Workspace"/> was read after the
    /// commit; <see cref="MutationSummary"/> is the rebuilt preview's summary.
    /// </summary>
    public sealed record Applied(DeckWorkspace Workspace, DeckImportMutationSummary MutationSummary)
        : DeckImportApplyOutcome;

    /// <summary>
    /// The deck does not exist, belongs to another owner, or was deleted before the apply
    /// took its lock (<c>404</c> <c>deck-not-found</c>); nothing changed. It is also the
    /// answer when the apply committed but the deck was deleted before the workspace read
    /// that follows the commit.
    /// </summary>
    public sealed record NotFound : DeckImportApplyOutcome;

    /// <summary>
    /// A fingerprint differed, a referenced catalog row was gone, a foreign-key violation
    /// rolled the apply back, or the single deadlock retry deadlocked again (<c>409</c>
    /// <c>deck-import-stale</c>). Nothing changed.
    /// </summary>
    public sealed record Stale : DeckImportApplyOutcome;

    /// <summary>
    /// Both fingerprints matched but the rebuilt preview is incomplete (<c>422</c>
    /// <c>deck-import-incomplete</c>, the preview as an extension member). Nothing changed.
    /// </summary>
    public sealed record Incomplete(DeckImportPreview Preview) : DeckImportApplyOutcome;
}

/// <summary>
/// Text import into an existing deck: a non-mutating preview, and an apply that rebuilds the
/// preview and verifies it. The server holds no preview between requests.
/// <para>
/// <b>Caller.</b> The transport has passed the deck availability gate, parsed the deck
/// identifier (a malformed one answers <c>deck-not-found</c> without calling), parsed the
/// mode token with <see cref="DeckImportModeTokens.TryParse"/> (any other value is its
/// <c>400</c> on <c>mode</c>), and, for a file, enforced one part with an accepted extension.
/// It passes its own current user's identifier; the service trusts it.
/// </para>
/// <para>
/// <b>Assembly.</b> Both operations build the preview the same way: parse the bytes with
/// <see cref="Parsing.DeckImportTextParser"/>; when the parse has no error, resolve every row
/// in one <see cref="Catalog.Contracts.ICatalogImportResolver.ResolveAsync"/> call on the
/// operation's transaction (<c>catalog_not_synced</c> yields no row); then add the
/// <c>quantity_too_large</c> and integrity issues and the mutation summary against the deck's
/// current entries and commanders.
/// </para>
/// <para>
/// <b>Events.</b> A preview emits the frozen previewed event with its source. An apply emits
/// only the applied, stale, or incomplete event, with operation <c>apply</c>, and never the
/// previewed event for its rebuilt preview; a not-found apply that wrote nothing emits none.
/// </para>
/// </summary>
internal interface IDeckImportService
{
    /// <summary>
    /// Builds a preview without a deck lock, in one read-only <c>REPEATABLE READ</c>
    /// transaction that holds the owner check, the deck and fingerprint read, and resolution,
    /// so all three see one snapshot. Returns
    /// <see cref="DeckImportPreviewOutcome.Previewed"/> or
    /// <see cref="DeckImportPreviewOutcome.NotFound"/>.
    /// </summary>
    /// <param name="source">
    /// The bytes to parse: pasted text's UTF-8 bytes, or an upload's raw bytes. The size limit
    /// is the parser's, so oversized input within the transport's body limit previews
    /// incomplete with <c>input_too_large</c>.
    /// </param>
    /// <param name="sourceKind">Whether the bytes were pasted or uploaded, for the previewed event.</param>
    Task<DeckImportPreviewOutcome> PreviewAsync(
        Guid ownerId,
        Guid deckId,
        DeckImportMode mode,
        ReadOnlyMemory<byte> source,
        DeckImportSource sourceKind,
        CancellationToken cancellationToken);

    /// <summary>
    /// Applies in one <c>READ COMMITTED</c> transaction, in this order: lock the deck row
    /// <c>FOR UPDATE</c> scoped to the owner (none: <see cref="DeckImportApplyOutcome.NotFound"/>);
    /// compare the current deck fingerprint with the request's; rebuild the preview from the
    /// text's UTF-8 bytes and the mode on this transaction and compare its fingerprint; require
    /// it complete; take
    /// <see cref="Catalog.Contracts.ICatalogImportResolver.LockReferencesAsync"/> for every
    /// Oracle card and print the import writes or the deck already references (a missing row
    /// is stale); then delete, then insert and update as the mode says. A fingerprint mismatch
    /// is stale before any destructive statement; a <c>23503</c> rolls back as stale. A
    /// <c>40P01</c> rolls back and retries once from the deck lock with a full rebuild; a
    /// second is stale. Client-supplied card or print identifiers are never read: the import
    /// writes only what the rebuilt preview resolved. Returns
    /// <see cref="DeckImportApplyOutcome.Applied"/>,
    /// <see cref="DeckImportApplyOutcome.NotFound"/>,
    /// <see cref="DeckImportApplyOutcome.Stale"/>, or
    /// <see cref="DeckImportApplyOutcome.Incomplete"/>.
    /// </summary>
    Task<DeckImportApplyOutcome> ApplyAsync(
        Guid ownerId,
        Guid deckId,
        DeckImportApplyRequest request,
        CancellationToken cancellationToken);
}
