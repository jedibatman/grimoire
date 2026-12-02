using System.Data;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Grimoire.Server.Features.Collection.Internal.Import;

/// <summary>How an import apply ends.</summary>
internal abstract record CollectionImportApplyOutcome
{
    private CollectionImportApplyOutcome()
    {
    }

    /// <summary>Committed: the copies added, the groups they joined or formed, and the rows skipped.</summary>
    public sealed record Applied(int CopiesAdded, int GroupsTouched, int RowsSkipped) : CollectionImportApplyOutcome;

    /// <summary>
    /// The rebuilt preview differs from the one the owner confirmed, or a resolved print is
    /// gone. <paramref name="Reason"/> is the refusal event's token; the wire omits it.
    /// </summary>
    public sealed record Stale(string Reason) : CollectionImportApplyOutcome;

    /// <summary>The rebuilt preview matches but cannot be applied.</summary>
    public sealed record Incomplete(CollectionImportPreview Preview) : CollectionImportApplyOutcome;

    /// <summary>The second deadlock.</summary>
    public sealed record Conflict : CollectionImportApplyOutcome;

    /// <summary>The collection gate failed inside the apply.</summary>
    public sealed record Unavailable(CollectionState State) : CollectionImportApplyOutcome;
}

/// <summary>
/// The import's transactions (design Decision 6). A preview reads in one read-only
/// <c>REPEATABLE READ</c> transaction. An apply is one collection mutation: under the owner's
/// lock it re-parses and re-resolves the source text, holds every resolved print
/// <c>FOR KEY SHARE</c>, compares the rebuilt preview's fingerprint (stale before
/// incomplete), and inserts the copies; observers hear one create after commit.
/// </summary>
internal sealed class CollectionImportService(
    IDbContextFactory<CollectionDbContext> contexts,
    CollectionImportPreviewBuilder builder,
    ICatalogImportResolver catalog,
    ICollectionStateProbe probe,
    CollectionMutationNotifier notifier,
    ICollectionFaults faults,
    TimeProvider time,
    ILogger<CollectionImportService> logger)
{
    /// <summary>The kind token the retry and conflict events log.</summary>
    public const string KindToken = "import";

    private const string StaleOutcome = "stale";
    private const string IncompleteOutcome = "incomplete";
    private const string PreviewFingerprintReason = "preview_fingerprint";
    private const string CatalogReferenceReason = "catalog_reference";

    private readonly CollectionMutationRunner _runner = new(contexts, probe, notifier, faults, time, logger);

    public async Task<CollectionImportPreview> PreviewAsync(ReadOnlyMemory<byte> upload, CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        var parse = CollectionImportParser.Parse(upload.Span);
        CollectionImportPreview preview;
        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        {
            await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
            await context.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
            preview = await builder.BuildAsync(parse, transaction.GetDbTransaction(), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        DiagnosticEvents.CollectionImportPreviewed(
            logger,
            preview.Complete,
            preview.Totals.RowsRead,
            preview.Totals.ImportableRows,
            preview.Totals.SkippedRows,
            SkippedCodes(preview),
            FileCodes(preview),
            _runner.ElapsedMilliseconds(started));
        return preview;
    }

    public async Task<CollectionImportApplyOutcome> ApplyAsync(
        Guid ownerId,
        string sourceText,
        string previewFingerprint,
        string transport,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceText);
        ArgumentNullException.ThrowIfNull(previewFingerprint);

        var parse = CollectionImportParser.Parse(sourceText);
        CollectionImportPreview? rebuilt = null;
        var started = time.GetTimestamp();
        var answers = new ImportAnswers(logger, _runner, () => rebuilt, started);
        return await _runner.RunAsync(ownerId, CollectionMutationKind.Create, KindToken, transport, answers, async (context, attempt, ct) =>
        {
            var transaction = context.Database.CurrentTransaction?.GetDbTransaction()
                ?? throw new InvalidOperationException("The import apply runs inside the mutation transaction.");

            // Steps 1 and 3: re-resolve and rebuild; step 2: hold every resolved print before
            // any collection row is touched.
            var preview = await builder.BuildAsync(parse, transaction, ct);
            rebuilt = preview;
            await faults.AtAsync(CollectionFaultPoint.AfterPrintResolved, attempt, ct);
            var printIds = preview.Rows
                .Where(static row => row.Print is not null)
                .Select(static row => row.Print!.Id)
                .Distinct()
                .ToList();
            if (printIds.Count > 0)
            {
                var locks = await catalog.LockReferencesAsync([], printIds, transaction, ct);
                if (locks.MissingPrintIds.Count > 0)
                {
                    return new CollectionMutationAttempt<CollectionImportApplyOutcome>.Done(new CollectionImportApplyOutcome.Stale(CatalogReferenceReason));
                }
            }

            if (!string.Equals(preview.Fingerprint, previewFingerprint, StringComparison.Ordinal))
            {
                return new CollectionMutationAttempt<CollectionImportApplyOutcome>.Done(new CollectionImportApplyOutcome.Stale(PreviewFingerprintReason));
            }

            if (!preview.Complete)
            {
                return new CollectionMutationAttempt<CollectionImportApplyOutcome>.Done(
                    new CollectionImportApplyOutcome.Incomplete(preview));
            }

            // Step 4: the copies.
            var inserted = await CollectionImportWriter.InsertAsync(context, ownerId, preview.Rows, _runner.Now(), ct);
            await faults.AtAsync(CollectionFaultPoint.AfterInsert, attempt, ct);

            return new CollectionMutationAttempt<CollectionImportApplyOutcome>.Commit((mutationStarted, _) =>
            {
                DiagnosticEvents.CollectionImportApplied(
                    logger,
                    preview.Totals.RowsRead,
                    preview.Totals.ImportableRows,
                    preview.Totals.SkippedRows,
                    SkippedCodes(preview),
                    inserted,
                    _runner.ElapsedMilliseconds(mutationStarted));
                return Task.FromResult<CollectionImportApplyOutcome>(new CollectionImportApplyOutcome.Applied(
                    inserted,
                    preview.Totals.ImportGroups,
                    preview.Totals.SkippedRows));
            });
        }, cancellationToken);
    }

    /// <summary>The row-error codes of the skipped rows, one per skipped row.</summary>
    private static IEnumerable<string> SkippedCodes(CollectionImportPreview preview) =>
        preview.Issues
            .Where(static issue => issue.Severity == CollectionImportIssueSeverity.Error && issue.LineNumber is not null)
            .Select(static issue => issue.Code);

    private static IEnumerable<string> FileCodes(CollectionImportPreview preview) =>
        preview.Issues.Where(static issue => issue.LineNumber is null).Select(static issue => issue.Code);

    private sealed class ImportAnswers(
        ILogger logger,
        CollectionMutationRunner runner,
        Func<CollectionImportPreview?> rebuilt,
        long started)
        : ICollectionMutationAnswers<CollectionImportApplyOutcome>
    {
        public CollectionImportApplyOutcome Refused(CollectionImportApplyOutcome result)
        {
            switch (result)
            {
                case CollectionImportApplyOutcome.Stale stale:
                    Log(StaleOutcome, stale.Reason);
                    break;
                case CollectionImportApplyOutcome.Incomplete:
                    Log(IncompleteOutcome, IncompleteOutcome);
                    break;
            }

            return result;
        }

        public CollectionImportApplyOutcome PrintReferenceRemoved() => Refused(new CollectionImportApplyOutcome.Stale(CatalogReferenceReason));

        // The owner vanished mid-apply; nothing was written, and there is no import resource to be missing.
        public CollectionImportApplyOutcome OwnerRemoved() => new CollectionImportApplyOutcome.Conflict();

        public CollectionImportApplyOutcome Conflict() => new CollectionImportApplyOutcome.Conflict();

        public CollectionImportApplyOutcome Unavailable(CollectionState state) => new CollectionImportApplyOutcome.Unavailable(state);

        private void Log(string outcome, string reason)
        {
            var preview = rebuilt();
            DiagnosticEvents.CollectionImportRefused(
                logger,
                outcome,
                reason,
                preview?.Totals.RowsRead ?? 0,
                preview?.Totals.ImportableRows ?? 0,
                preview?.Totals.SkippedRows ?? 0,
                preview is null ? [] : SkippedCodes(preview),
                preview is null ? [] : FileCodes(preview),
                runner.ElapsedMilliseconds(started));
        }
    }
}
