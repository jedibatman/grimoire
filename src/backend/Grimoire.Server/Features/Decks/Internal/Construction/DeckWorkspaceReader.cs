using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Features.Decks.Internal.Reporting;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Decks.Internal.Construction;

/// <summary>
/// The one <see cref="IDeckWorkspaceReader"/>: the owner's deck list, and one deck's
/// workspace read in one read-only <c>REPEATABLE READ</c> transaction and then presented
/// through the workspace report's single catalog card read.
/// </summary>
internal sealed class DeckWorkspaceReader(
    IDbContextFactory<DecksDbContext> contexts,
    IDeckReportService reports) : IDeckWorkspaceReader
{
    public async Task<IReadOnlyList<DeckSummary>> ListAsync(Guid ownerId, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var decks = await DeckConstructionStore.ListOwnedDecksAsync(context, ownerId, cancellationToken);
        return [.. decks.Select(Summary)];
    }

    public async Task<DeckWorkspace?> ReadAsync(Guid ownerId, Guid deckId, CancellationToken cancellationToken)
    {
        var snapshot = await DeckSnapshotReads.ReadAsync(contexts, ownerId, deckId, cancellationToken);
        if (snapshot is null)
        {
            return null;
        }

        var (deck, content) = snapshot.Value;
        var result = await reports.BuildAsync(
            new DeckReportRequest(
                ownerId,
                deck.Format,
                [.. content.Entries.Select(static entry => new DeckReportEntry(
                    entry.Id,
                    DeckSections.FromToken(entry.Section),
                    entry.OracleCardId,
                    entry.CatalogPrintId,
                    entry.Quantity,
                    DeckConstructionStore.Utc(entry.InsertedAt)))],
                [.. content.Commanders.Select(static commander =>
                    new DeckCardReference(commander.OracleCardId, commander.CatalogPrintId))]),
            cancellationToken);

        IReadOnlyDictionary<Guid, DeckCatalogCard>? cards = null;
        IReadOnlyDictionary<Guid, DeckCatalogPrint>? prints = null;
        CatalogState catalogState;
        DeckReport? report;
        switch (result)
        {
            case DeckReportResult.Built built:
                (catalogState, report, cards, prints) = (CatalogState.Available, built.Report, built.Cards, built.Prints);
                break;
            case DeckReportResult.CatalogUnavailable unavailable:
                (catalogState, report) = (unavailable.State, null);
                break;
            default:
                throw new InvalidOperationException("Unknown deck report result.");
        }

        return new DeckWorkspace(
            new DeckWorkspaceDeck(
                deck.Id,
                deck.Name,
                deck.Format,
                deck.Notes,
                DeckConstructionStore.Utc(deck.InsertedAt),
                DeckConstructionStore.Utc(deck.UpdatedAt)),
            content.Fingerprint,
            catalogState,
            [.. content.Entries.Select(entry => new DeckWorkspaceEntry(
                entry.Id,
                DeckSections.FromToken(entry.Section),
                entry.OracleCardId,
                entry.CatalogPrintId,
                entry.Quantity,
                Card(cards, prints, entry.OracleCardId, entry.CatalogPrintId)))],
            [.. content.Commanders.Select(commander => new DeckWorkspaceCommander(
                commander.Id,
                commander.Position,
                commander.Role,
                commander.CommanderDesignationId,
                commander.OracleCardId,
                commander.CatalogPrintId,
                Card(cards, prints, commander.OracleCardId, commander.CatalogPrintId)))],
            report);
    }

    public static DeckSummary Summary(DeckRow deck) => new(
        deck.Id,
        deck.Name,
        deck.Format,
        DeckConstructionStore.Utc(deck.InsertedAt),
        DeckConstructionStore.Utc(deck.UpdatedAt));

    /// <summary>
    /// The card as the workspace shows it, or null when the cards were not read or the read
    /// no longer holds the Oracle card. The exact print is the display print when the read
    /// holds it; otherwise the featured print.
    /// </summary>
    private static DeckWorkspaceCard? Card(
        IReadOnlyDictionary<Guid, DeckCatalogCard>? cards,
        IReadOnlyDictionary<Guid, DeckCatalogPrint>? prints,
        Guid oracleCardId,
        Guid? printId)
    {
        if (cards is null || !cards.TryGetValue(oracleCardId, out var card))
        {
            return null;
        }

        var facts = card.Facts;
        var display = printId is { } id && prints is not null && prints.TryGetValue(id, out var exact)
            ? exact
            : card.FeaturedPrint;
        IReadOnlyList<DeckWorkspaceCardFace> faces = facts.CardFaces is { IsDefaultOrEmpty: false } cardFaces
            ? [.. cardFaces.Select(face => new DeckWorkspaceCardFace(
                face.Name ?? facts.PayloadName,
                face.ManaCost ?? facts.PayloadManaCost,
                face.TypeLine ?? facts.PayloadTypeLine))]
            : [];
        return new DeckWorkspaceCard(
            facts.Name,
            facts.Layout,
            facts.PayloadManaCost,
            facts.PayloadTypeLine,
            facts.Cmc,
            facts.ColorIdentity is { IsDefault: false } colors ? colors : null,
            faces,
            display);
    }
}

/// <summary>The owner-scoped deck and content reads shared by the workspace and the published reader.</summary>
internal static class DeckSnapshotReads
{
    /// <summary>
    /// The owner's deck and its content from one read-only <c>REPEATABLE READ</c>
    /// transaction, or null when the deck does not exist or belongs to another owner.
    /// </summary>
    public static async Task<(DeckRow Deck, DeckContent Content)?> ReadAsync(
        IDbContextFactory<DecksDbContext> contexts,
        Guid ownerId,
        Guid deckId,
        CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(DeckIsolation.Read, cancellationToken);
        await DeckConstructionStore.SetReadOnlyAsync(context, cancellationToken);
        var deck = await DeckConstructionStore.ReadOwnedDeckAsync(context, ownerId, deckId, cancellationToken);
        if (deck is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return null;
        }

        var content = await DeckConstructionStore.ReadContentAsync(context, deckId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (deck, content);
    }
}

/// <summary>Stored section tokens as <see cref="DeckSection"/> values.</summary>
internal static class DeckSections
{
    public static DeckSection FromToken(string token) => token switch
    {
        "mainboard" => DeckSection.Mainboard,
        "sideboard" => DeckSection.Sideboard,
        "maybeboard" => DeckSection.Maybeboard,
        "commander" => DeckSection.Commander,
        _ => throw new InvalidOperationException("A stored deck section is not a known token.")
    };
}
