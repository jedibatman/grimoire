using System.Data.Common;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.Infrastructure.Diagnostics;
using static Grimoire.Server.Features.Collection.Internal.Backup.CollectionBackupFormat;

namespace Grimoire.Server.Features.Collection.Internal.Backup;

/// <summary>A backup plan: the planner's decisions, with the preview fingerprint, the source hash, and the prints the apply holds.</summary>
internal sealed record GrimoireBackupImportPlan(
    CollectionBackupPlan Backup,
    string PreviewFingerprint,
    string SourceHash,
    IReadOnlyList<Guid> PrintIds)
    : CollectionImportPlan(Backup.Complete, PreviewFingerprint, SourceHash, PrintIds);

/// <summary>A backup apply's six counts; it changed the collection when it created, updated, or deleted a copy.</summary>
internal sealed record GrimoireBackupImportApplied(
    int CopiesCreated,
    int CopiesUpdated,
    int CopiesDeleted,
    int CopiesUnchanged,
    int CopiesKeptNewer,
    int CopiesSkipped)
    : CollectionImportApplied(CopiesCreated + CopiesUpdated + CopiesDeleted > 0);

/// <summary>
/// The <c>grimoire-backup</c> import provider (design Decisions 5 to 9 and 14). A plan reads the
/// file, resolves its print ids through the catalog with no keys, reads the owner's copies,
/// plans, and fingerprints; it only reads. A write deletes, updates, then inserts in batches of
/// 1,000, and inserts a created copy under its row id, else the first id of its derived chain no
/// copy holds, else a new random id (Copy Id Across Owners). It notifies observers with the
/// update kind, retries under the kind token <c>backup</c>, and logs <c>1752</c> to <c>1754</c>.
/// </summary>
internal sealed class GrimoireBackupImportProvider(
    ICatalogPrintLookup prints,
    ILogger<GrimoireBackupImportProvider> logger) : ICollectionImportProvider
{
    public const string Id = "grimoire-backup";

    /// <summary>How many random ids a copy may try once its whole derived chain is held; one is all but certain.</summary>
    private const int RandomIdAttempts = 3;

    public string FormatId => Id;

    public string DisplayName => "Grimoire backup";

    public IReadOnlyList<string> AcceptedFileTypes { get; } = [$".{FileExtension}", ".json", "application/json", MediaType];

    public int FileLimitBytes => (int)MaxFileBytes;

    public int BodyLimitBytes => (int)MaxRequestBodyBytes;

    public IReadOnlyList<string> Modes => CollectionBackupFormat.Modes;

    public string DefaultMode => MergeMode;

    public CollectionMutationKind MutationKind => CollectionMutationKind.Update;

    public string KindToken => "backup";

    public string MissingFileMessage => "Choose a Grimoire backup file.";

    /// <summary>Plans the file. It only reads: the owner's copies through the context, then the catalog on the transaction.</summary>
    public async Task<CollectionImportPlan> PlanAsync(
        CollectionImportPlanInput input,
        CollectionDbContext context,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(context);

        var document = CollectionBackupReader.Read(input.File.Span);
        var mode = input.Mode switch
        {
            MergeMode => CollectionBackupMode.Merge,
            ReplaceMode => CollectionBackupMode.Replace,
            _ => throw new ArgumentException("The routes admit only the backup's modes.", nameof(input))
        };

        var ownerCopies = new List<CollectionBackupCopy>();
        await foreach (var copy in CollectionBackupStore.ReadOwnerCopiesAsync(context, input.OwnerId, cancellationToken))
        {
            ownerCopies.Add(copy);
        }

        var printIds = document.Rows.Select(static row => row.Copy?.CatalogPrintId).OfType<Guid>().Distinct().ToList();
        var resolution = await prints.ResolveForImportAsync(printIds, [], transaction, cancellationToken);
        var (catalogReady, resolved) = resolution switch
        {
            CatalogImportPrintResolution.Resolved found => (true, found.PrintsById),
            _ => (false, new Dictionary<Guid, CatalogPrintReference>())
        };

        var plan = CollectionBackupPlanner.Plan(document, mode, catalogReady, resolved, ownerCopies, input.OwnerId, input.Now);
        var sourceHash = CollectionBackupFingerprint.SourceHash(input.File.Span);
        var fingerprint = CollectionBackupFingerprint.Compute(sourceHash, CollectionBackupFingerprint.CollectionDigest(ownerCopies), plan);
        Guid[] held =
        [
            .. plan.Rows
                .Where(static row => row.Action != CollectionBackupTokens.Skipped)
                .Select(static row => row.Written?.CatalogPrintId)
                .OfType<Guid>()
                .Distinct()
        ];
        return new GrimoireBackupImportPlan(plan, fingerprint, sourceHash, held);
    }

    public async Task<CollectionImportApplied> WriteAsync(
        CollectionImportPlan plan,
        CollectionDbContext context,
        Guid ownerId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var backup = Backup(plan);
        var totals = backup.Totals;

        var deleted = await CollectionBackupStore.DeleteCopiesAsync(
            context, ownerId, [.. backup.Deletions.Select(static copy => copy.Id)], cancellationToken);
        Expect(totals.CopiesToDelete, deleted, "deleted");

        var updated = await CollectionBackupStore.UpdateCopiesAsync(
            context, ownerId, [.. Written(backup, CollectionBackupTokens.Update)], cancellationToken);
        Expect(totals.CopiesToUpdate, updated, "updated");

        var created = 0;
        foreach (var batch in backup.Rows.Where(static row => row.Action == CollectionBackupTokens.Create).Chunk(CollectionBackupStore.BatchSize))
        {
            created += await InsertAsync(context, ownerId, batch, cancellationToken);
        }

        Expect(totals.CopiesToCreate, created, "created");
        return new GrimoireBackupImportApplied(
            created, updated, deleted, totals.CopiesUnchanged, totals.CopiesKeptNewer, totals.CopiesSkipped);
    }

    public void LogPreviewed(CollectionImportPlan plan, double elapsedMilliseconds)
    {
        var backup = Backup(plan);
        var totals = backup.Totals;
        DiagnosticEvents.CollectionBackupPreviewed(
            logger,
            CollectionBackupTokens.Mode(backup.Mode),
            backup.Complete,
            totals.CopiesRead,
            totals.CopiesToCreate,
            totals.CopiesToUpdate,
            totals.CopiesUnchanged,
            totals.CopiesKeptNewer,
            totals.CopiesSkipped,
            totals.CopiesToDelete,
            backup.Issues.Where(static issue => issue.Index is not null).Select(static issue => issue.Code),
            backup.FileIssue is { } fileIssue ? [fileIssue.Code] : [],
            elapsedMilliseconds);
    }

    public void LogApplied(CollectionImportPlan plan, CollectionImportApplied applied, double elapsedMilliseconds)
    {
        var counts = applied as GrimoireBackupImportApplied
            ?? throw new InvalidOperationException("The backup provider logs only its own applies.");
        DiagnosticEvents.CollectionBackupApplied(
            logger,
            CollectionBackupTokens.Mode(Backup(plan).Mode),
            counts.CopiesCreated,
            counts.CopiesUpdated,
            counts.CopiesDeleted,
            counts.CopiesUnchanged,
            counts.CopiesKeptNewer,
            counts.CopiesSkipped,
            elapsedMilliseconds);
    }

    public void LogRefused(CollectionImportPlan? plan, string outcome, string reason, double elapsedMilliseconds) =>
        DiagnosticEvents.CollectionBackupRefused(
            logger,
            plan is null ? "unknown" : CollectionBackupTokens.Mode(Backup(plan).Mode),
            outcome,
            reason);

    /// <summary>
    /// Inserts one batch of created rows: each under its row id, and each one a copy of any
    /// owner already holds under its next candidate (the derived chain in order, then a random
    /// id) until every row is in. Each batch goes in id order, so two applies inserting the same
    /// ids at once take their row locks in one order instead of deadlocking. Answers how many it
    /// inserted.
    /// </summary>
    private static async Task<int> InsertAsync(
        CollectionDbContext context,
        Guid ownerId,
        IReadOnlyList<CollectionBackupPlannedRow> rows,
        CancellationToken cancellationToken)
    {
        var pending = rows
            .Select(static row => new PendingCopy(
                row.Written ?? throw new InvalidOperationException("A created row carries its written copy."),
                row.CopyId ?? throw new InvalidOperationException("A created row carries its copy id."),
                Candidate: 0))
            .ToList();
        var inserted = 0;
        while (pending.Count > 0)
        {
            var written = await CollectionBackupStore.InsertCopiesAsync(
                context, ownerId, [.. pending.Select(static copy => copy.Copy).OrderBy(static copy => copy.Id, IdOrder)], cancellationToken);
            inserted += written.Count;
            pending = [.. pending.Where(copy => !written.Contains(copy.Copy.Id)).Select(copy => copy.Next(ownerId))];
        }

        return inserted;
    }

    private static IEnumerable<CollectionBackupCopy> Written(CollectionBackupPlan plan, string action) =>
        plan.Rows.Where(row => row.Action == action).Select(static row =>
            row.Written ?? throw new InvalidOperationException("A written row carries its written copy."));

    // Under the owner lock the owner's copies cannot change between the plan and the write, so a
    // count that differs is a defect; throwing rolls the whole apply back.
    private static void Expect(int planned, int written, string what)
    {
        if (planned != written)
        {
            throw new InvalidOperationException($"The backup apply {what} {written} copies, not the {planned} it planned.");
        }
    }

    private static CollectionBackupPlan Backup(CollectionImportPlan plan) =>
        plan is GrimoireBackupImportPlan backup
            ? backup.Backup
            : throw new InvalidOperationException("The backup provider plans and writes only its own plans.");

    /// <summary>
    /// A created copy waiting to be inserted under <see cref="CollectionBackupCopy.Id"/>, its
    /// candidate number: 0 the row id, 1 to 9 the derived chain, then random ids.
    /// </summary>
    private sealed record PendingCopy(CollectionBackupCopy Copy, Guid RowId, int Candidate)
    {
        public PendingCopy Next(Guid ownerId)
        {
            var next = Candidate + 1;
            if (next <= CollectionBackupIds.ChainLength)
            {
                return this with { Copy = Copy with { Id = CollectionBackupIds.DeriveChain(ownerId, RowId)[next - 1] }, Candidate = next };
            }

            if (next > CollectionBackupIds.ChainLength + RandomIdAttempts)
            {
                throw new InvalidOperationException("No id could be found for a restored copy.");
            }

            return this with { Copy = Copy with { Id = Guid.NewGuid() }, Candidate = next };
        }
    }
}
