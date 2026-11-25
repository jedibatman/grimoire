using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Grimoire.Server.Features.Playtesting.Internal.Banlists;

/// <summary>A banlist snapshot to insert, with every entry already resolved.</summary>
/// <param name="Format">The format token, for example <c>commander</c>.</param>
/// <param name="SourceKind"><c>url</c>, <c>file</c>, or <c>manual</c>.</param>
/// <param name="SourceUri">Where the source came from.</param>
/// <param name="SourceVersion">The stored version: the given one, or the fingerprint.</param>
/// <param name="SourceSha256">The source fingerprint.</param>
/// <param name="EffectiveDate">The date the banlist takes effect, if given.</param>
/// <param name="Entries">The entries in file order.</param>
internal sealed record BanlistSnapshotDraft(
    string Format,
    string SourceKind,
    string SourceUri,
    string SourceVersion,
    string SourceSha256,
    DateOnly? EffectiveDate,
    IReadOnlyList<BanlistEntryDraft> Entries)
{
    /// <summary>Card names, the URI, and the version are never printed, even when the record is.</summary>
    public override string ToString() => nameof(BanlistSnapshotDraft);
}

/// <summary>One resolved banlist entry to insert.</summary>
internal sealed record BanlistEntryDraft(
    string SourceName,
    string NormalizedName,
    string RestrictionKind,
    string? ConditionText,
    string? Category,
    Guid? OracleCardId,
    string ResolutionStatus,
    string? ResolutionNotes)
{
    /// <summary>The card name is never printed, even when the record is.</summary>
    public override string ToString() => nameof(BanlistEntryDraft);
}

/// <summary>The resolution tokens a banlist entry stores.</summary>
internal static class BanlistResolution
{
    public const string Resolved = "resolved";
    public const string Unresolved = "unresolved";
    public const string Ambiguous = "ambiguous";
    public const string Category = "category";
}

/// <summary>The stored snapshot's identifier and counts, or a refused duplicate.</summary>
internal abstract record BanlistWriteResult
{
    private BanlistWriteResult()
    {
    }

    /// <summary>The snapshot and its entries were inserted, completed, with these counts.</summary>
    public sealed record Stored(Guid SnapshotId, int EntryCount, int UnresolvedEntryCount) : BanlistWriteResult;

    /// <summary>A snapshot with the same format and fingerprint exists; nothing was inserted.</summary>
    public sealed record Duplicate : BanlistWriteResult;
}

/// <summary>Inserts one completed banlist snapshot with its entries.</summary>
internal interface IBanlistSnapshotWriter
{
    Task<BanlistWriteResult> InsertAsync(BanlistSnapshotDraft draft, CancellationToken cancellationToken);
}

/// <summary>
/// The one Playtesting type that touches the banlist tables, and only to insert: it computes
/// the snapshot's counts from the resolved drafts first, then adds the snapshot and its entries
/// to a fresh <see cref="PlaytestingDbContext"/> and saves once, so both tables change in one
/// transaction and no row is ever updated. The web role holds only <c>INSERT</c> (from the
/// rules shape step) and <c>SELECT</c> (from the deck shape step) there. It never queries,
/// finds, updates, or removes a banlist row; a repeated format and fingerprint is detected
/// only by the unique index refusing the insert. Every banlist read goes through the published
/// Decks reader.
/// </summary>
internal sealed class BanlistSnapshotWriter(
    IDbContextFactory<PlaytestingDbContext> contexts,
    TimeProvider time) : IBanlistSnapshotWriter
{
    public const string CompletedStatus = "completed";

    /// <summary>The deck shape's unique index on <c>(format, source_sha256)</c>.</summary>
    public const string SourceIndex = "mtg_banlist_snapshots_format_source_sha256_index";

    public async Task<BanlistWriteResult> InsertAsync(BanlistSnapshotDraft draft, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var entryCount = draft.Entries.Count;
        var unresolvedCount = draft.Entries.Count(static entry =>
            entry.ResolutionStatus is BanlistResolution.Unresolved or BanlistResolution.Ambiguous);
        var ticks = time.GetUtcNow().UtcTicks;
        var now = new DateTime(ticks - (ticks % TimeSpan.TicksPerSecond), DateTimeKind.Unspecified);
        var snapshotId = Guid.CreateVersion7();

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        context.BanlistSnapshots.Add(new BanlistSnapshotRow
        {
            Id = snapshotId,
            Format = draft.Format,
            SourceKind = draft.SourceKind,
            SourceUri = draft.SourceUri,
            SourceVersion = draft.SourceVersion,
            SourceSha256 = draft.SourceSha256,
            EffectiveDate = draft.EffectiveDate,
            Status = CompletedStatus,
            EntryCount = entryCount,
            UnresolvedEntryCount = unresolvedCount,
            ErrorSummary = null,
            IngestedAt = now,
            InsertedAt = now,
            UpdatedAt = now
        });
        foreach (var entry in draft.Entries)
        {
            context.BanlistEntries.Add(new BanlistEntryRow
            {
                Id = Guid.CreateVersion7(),
                BanlistSnapshotId = snapshotId,
                Format = draft.Format,
                SourceName = entry.SourceName,
                NormalizedName = entry.NormalizedName,
                RestrictionKind = entry.RestrictionKind,
                ConditionText = entry.ConditionText,
                Category = entry.Category,
                OracleCardId = entry.OracleCardId,
                ResolutionStatus = entry.ResolutionStatus,
                ResolutionNotes = entry.ResolutionNotes,
                InsertedAt = now,
                UpdatedAt = now
            });
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: SourceIndex
        })
        {
            return new BanlistWriteResult.Duplicate();
        }

        return new BanlistWriteResult.Stored(snapshotId, entryCount, unresolvedCount);
    }
}
