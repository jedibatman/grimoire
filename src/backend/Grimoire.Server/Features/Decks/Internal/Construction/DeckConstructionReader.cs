using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Decks.Internal.Construction;

/// <summary>
/// The one <see cref="IDeckConstructionReader"/>: behind the deck gate, the owner's deck
/// construction from one read-only <c>REPEATABLE READ</c> transaction, and the owner's
/// Commander-format deck summaries.
/// </summary>
internal sealed class DeckConstructionReader(
    IDecksAvailabilityGate gate,
    IDbContextFactory<DecksDbContext> contexts) : IDeckConstructionReader
{
    public async Task<DecksResult<DeckConstruction?>> ReadAsync(
        Guid ownerId,
        Guid deckId,
        CancellationToken cancellationToken)
    {
        var availability = await gate.CheckAsync(DiagnosticEvents.DecksContractTransport, cancellationToken);
        if (!availability.IsAvailable)
        {
            return new DecksResult<DeckConstruction?>.Unavailable(availability.State);
        }

        return new DecksResult<DeckConstruction?>.Available(await LoadAsync(contexts, ownerId, deckId, cancellationToken));
    }

    public async Task<DecksResult<IReadOnlyList<DeckSummary>>> ListCommanderDecksAsync(
        Guid ownerId,
        CancellationToken cancellationToken)
    {
        var availability = await gate.CheckAsync(DiagnosticEvents.DecksContractTransport, cancellationToken);
        if (!availability.IsAvailable)
        {
            return new DecksResult<IReadOnlyList<DeckSummary>>.Unavailable(availability.State);
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var decks = await DeckConstructionStore.ListOwnedCommanderDecksAsync(context, ownerId, cancellationToken);
        return new DecksResult<IReadOnlyList<DeckSummary>>.Available([.. decks.Select(DeckWorkspaceReader.Summary)]);
    }

    /// <summary>
    /// The owner's deck construction without a gate check, or null when the deck does not
    /// exist or belongs to another owner.
    /// </summary>
    public static async Task<DeckConstruction?> LoadAsync(
        IDbContextFactory<DecksDbContext> contexts,
        Guid ownerId,
        Guid deckId,
        CancellationToken cancellationToken)
    {
        var snapshot = await DeckSnapshotReads.ReadAsync(contexts, ownerId, deckId, cancellationToken);
        if (snapshot is null)
        {
            return null;
        }

        var (deck, content) = snapshot.Value;
        return new DeckConstruction(
            deck.Id,
            deck.Name,
            deck.Format,
            DeckConstructionStore.Utc(deck.InsertedAt),
            DeckConstructionStore.Utc(deck.UpdatedAt),
            content.Fingerprint,
            [.. content.Entries.Select(static entry => new DeckConstructionEntry(
                entry.Id,
                entry.Section,
                entry.OracleCardId,
                entry.CatalogPrintId,
                entry.Quantity))],
            [.. content.Commanders.Select(static commander => new DeckConstructionCommander(
                commander.Id,
                commander.Position,
                commander.Role,
                commander.CommanderDesignationId,
                commander.OracleCardId,
                commander.CatalogPrintId,
                DeckConstructionStore.Utc(commander.InsertedAt)))]);
    }
}
