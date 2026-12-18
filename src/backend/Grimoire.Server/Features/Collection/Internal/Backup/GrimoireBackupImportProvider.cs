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
/// 1,000: a created copy under its restored copy id (its row id), or a fresh id when it has none
/// (another account's file), and under a fresh id again when another account holds that id
/// (Account Marker). It notifies observers with the
/// update kind, retries under the kind token <c>backup</c>, and logs <c>1752</c> to <c>1754</c>.
/// </summary>
internal sealed class GrimoireBackupImportProvider(
    ICatalogPrintLookup prints,
    ILogger<GrimoireBackupImportProvider> logger) : ICollectionImportProvider
{
    public const string Id = "grimoire-backup";

    /// <summary>How many fresh ids a copy may try after an insert skipped it; one is all but certain.</summary>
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

    public bool AcceptsNoAccountIds => true;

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
        var noAccountIds = input.NoAccountIds switch
        {
            CollectionImportPlanInput.UseIds => CollectionBackupNoAccountIds.Use,
            CollectionImportPlanInput.NewIds => CollectionBackupNoAccountIds.New,
            _ => throw new ArgumentException("The routes admit only use or new as noAccountIds.", nameof(input))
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

        var plan = CollectionBackupPlanner.Plan(document, mode, noAccountIds, catalogReady, resolved, ownerCopies, input.OwnerId, input.Now);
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

        // Every created copy takes its id (its restored copy id, or a fresh id when it has none)
        // before the batches are cut, so the batches together go in id order.
        var creates = backup.Rows
            .Where(static row => row.Action == CollectionBackupTokens.Create)
            .Select(static row => (row.Written ?? throw new InvalidOperationException("A created row carries its written copy.")) with
            {
                Id = row.RestoredCopyId ?? Guid.NewGuid()
            })
            .OrderBy(static copy => copy.Id, IdOrder);
        var created = 0;
        foreach (var batch in creates.Chunk(CollectionBackupStore.BatchSize))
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
            AccountToken(backup),
            IdsToken(backup),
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
            AccountToken(Backup(plan)),
            IdsToken(Backup(plan)),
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
    /// Inserts one batch of created copies, each under the id it carries, and each one the
    /// statement skipped (another account holds the id) under a fresh id, at most
    /// <see cref="RandomIdAttempts"/> times, until every copy is in. The batches come in id order
    /// and each statement goes in id order, so two applies inserting the same ids at once take
    /// their row locks in one order instead of deadlocking. Answers how many it inserted.
    /// </summary>
    private static async Task<int> InsertAsync(
        CollectionDbContext context,
        Guid ownerId,
        IReadOnlyList<CollectionBackupCopy> copies,
        CancellationToken cancellationToken)
    {
        var pending = copies.Select(static copy => new PendingCopy(copy, Retries: 0)).ToList();
        var inserted = 0;
        while (pending.Count > 0)
        {
            var written = await CollectionBackupStore.InsertCopiesAsync(
                context, ownerId, [.. pending.Select(static copy => copy.Copy).OrderBy(static copy => copy.Id, IdOrder)], cancellationToken);
            inserted += written.Count;
            pending = [.. pending.Where(copy => !written.Contains(copy.Copy.Id)).Select(static copy => copy.Next())];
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

    // The account match token the events carry, never the marker; unknown when there is none.
    private static string AccountToken(CollectionBackupPlan plan) =>
        plan.Account is { } account ? CollectionBackupTokens.Account(account) : "unknown";

    // Whose ids the plan writes: the file's, or new ones; unknown when the account match is.
    private static string IdsToken(CollectionBackupPlan plan) =>
        plan.Account is null ? "unknown" : plan.FreshIds ? CollectionBackupTokens.NewIdsWritten : CollectionBackupTokens.FileIdsWritten;

    private static CollectionBackupPlan Backup(CollectionImportPlan plan) =>
        plan is GrimoireBackupImportPlan backup
            ? backup.Backup
            : throw new InvalidOperationException("The backup provider plans and writes only its own plans.");

    /// <summary>
    /// A created copy waiting to be inserted under <see cref="CollectionBackupCopy.Id"/>, and how
    /// many fresh ids it has tried after an insert skipped it.
    /// </summary>
    private sealed record PendingCopy(CollectionBackupCopy Copy, int Retries)
    {
        public PendingCopy Next()
        {
            // A fourth skip is a defect; throwing rolls the whole apply back.
            if (Retries == RandomIdAttempts)
            {
                throw new InvalidOperationException("No id could be found for a restored copy.");
            }

            return new PendingCopy(Copy with { Id = Guid.NewGuid() }, Retries + 1);
        }
    }
}
