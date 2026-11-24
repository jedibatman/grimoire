using System.Data;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Decks.Internal.Banlists;

/// <summary>
/// The one <see cref="IDeckCommanderBanlistReader"/>. Behind the deck gate it reads the
/// latest completed snapshot for a format and its entries in one <c>REPEATABLE READ</c>
/// transaction, so the snapshot and its entries come from one database snapshot. It only
/// reads: Decks has no banlist writer, and the web role holds only <c>SELECT</c> on both
/// tables until the rules shape step grants <c>INSERT</c> to that step's own writer.
/// </summary>
internal sealed class DeckCommanderBanlistReader(
    IDecksAvailabilityGate gate,
    IDbContextFactory<DecksDbContext> contexts) : IDeckCommanderBanlistReader
{
    public const string CompletedStatus = "completed";

    public async Task<DecksResult<DeckCommanderBanlistSnapshot?>> ReadLatestAsync(
        string format,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(format);

        var availability = await gate.CheckAsync(DiagnosticEvents.DecksContractTransport, cancellationToken);
        if (!availability.IsAvailable)
        {
            return new DecksResult<DeckCommanderBanlistSnapshot?>.Unavailable(availability.State);
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Latest effective date first with undated snapshots last, then the latest ingestion
        // time. ingested_at holds whole seconds, so snapshots ingested within one second tie;
        // the spec leaves the choice open, and the identifier makes it the same on every read.
        var snapshot = await context.BanlistSnapshots
            .Where(row => row.Format == format && row.Status == CompletedStatus)
            .OrderByDescending(static row => row.EffectiveDate.HasValue)
            .ThenByDescending(static row => row.EffectiveDate)
            .ThenByDescending(static row => row.IngestedAt)
            .ThenByDescending(static row => row.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (snapshot is null)
        {
            await transaction.CommitAsync(cancellationToken);
            return new DecksResult<DeckCommanderBanlistSnapshot?>.Available(null);
        }

        var entries = await context.BanlistEntries
            .Where(row => row.BanlistSnapshotId == snapshot.Id)
            .OrderBy(static row => row.NormalizedName)
            .ThenBy(static row => row.SourceName)
            .ThenBy(static row => row.Id)
            .Select(static row => new DeckCommanderBanlistEntry(
                row.OracleCardId,
                row.SourceName,
                row.NormalizedName,
                row.RestrictionKind,
                row.ConditionText,
                row.Category,
                row.ResolutionStatus,
                row.ResolutionNotes))
            .ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new DecksResult<DeckCommanderBanlistSnapshot?>.Available(new DeckCommanderBanlistSnapshot(
            snapshot.Id,
            snapshot.Format,
            snapshot.SourceKind,
            snapshot.SourceUri,
            snapshot.SourceVersion,
            snapshot.SourceSha256,
            snapshot.EffectiveDate,
            snapshot.Status,
            new DateTimeOffset(DateTime.SpecifyKind(snapshot.IngestedAt, DateTimeKind.Utc)),
            snapshot.EntryCount,
            snapshot.UnresolvedEntryCount,
            entries));
    }
}
