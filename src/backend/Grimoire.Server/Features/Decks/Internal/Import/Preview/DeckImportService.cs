using System.Diagnostics;
using System.Text;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Grimoire.Server.Features.Decks.Internal.Import.Preview;

/// <summary>The stale reasons of the import stale event.</summary>
internal static class DeckImportStaleReasons
{
    public const string DeckFingerprint = "deck_fingerprint";
    public const string PreviewFingerprint = "preview_fingerprint";
    public const string CatalogReference = "catalog_reference";
    public const string Deadlock = "deadlock";
}

/// <summary>
/// The one <see cref="IDeckImportService"/>: a read-only preview, and an apply that rebuilds
/// the preview under the deck lock and writes only what it verified.
/// </summary>
internal sealed class DeckImportService(
    IDbContextFactory<DecksDbContext> contexts,
    DeckMutationRunner runner,
    DeckImportPreviewBuilder builder,
    ICatalogImportResolver resolver,
    IDeckWorkspaceReader workspaces,
    TimeProvider time,
    ILogger<DeckImportService> logger) : IDeckImportService
{
    public async Task<DeckImportPreviewOutcome> PreviewAsync(
        Guid ownerId,
        Guid deckId,
        DeckImportMode mode,
        ReadOnlyMemory<byte> source,
        DeckImportSource sourceKind,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        DeckImportPlan plan;
        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        {
            await using var transaction = await context.Database.BeginTransactionAsync(DeckIsolation.Read, cancellationToken);
            await DeckConstructionStore.SetReadOnlyAsync(context, cancellationToken);
            var deck = await DeckConstructionStore.ReadOwnedDeckAsync(context, ownerId, deckId, cancellationToken);
            if (deck is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new DeckImportPreviewOutcome.NotFound();
            }

            var content = await DeckConstructionStore.ReadContentAsync(context, deckId, cancellationToken);
            plan = await builder.BuildAsync(
                mode,
                source,
                deck.Format,
                content,
                transaction.GetDbTransaction(),
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        Previewed(logger, plan.Preview, sourceKind == DeckImportSource.File ? "file" : "text", Elapsed(started));
        return new DeckImportPreviewOutcome.Previewed(plan.Preview);
    }

    public async Task<DeckImportApplyOutcome> ApplyAsync(
        Guid ownerId,
        Guid deckId,
        DeckImportApplyRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var started = Stopwatch.GetTimestamp();
        var source = Encoding.UTF8.GetBytes(request.Text);
        var modeToken = DeckImportModeTokens.ToToken(request.Mode);

        var run = await runner.RunAsync<ApplyAnswer>(
            DeckMutationKind.ImportApply,
            async (attempt, token) =>
            {
                var context = attempt.Context;
                var deck = await DeckConstructionStore.LockOwnedDeckAsync(context, ownerId, deckId, token);
                if (deck is null)
                {
                    return DeckAttemptResult<ApplyAnswer>.RolledBack(new ApplyAnswer.NotFound());
                }

                await attempt.FaultAsync(DeckConstructionFaultPoint.AfterDeckLock, token);
                var content = await DeckConstructionStore.ReadContentAsync(context, deckId, token);
                if (!string.Equals(content.Fingerprint, request.DeckFingerprint, StringComparison.Ordinal))
                {
                    return DeckAttemptResult<ApplyAnswer>.RolledBack(new ApplyAnswer.Stale(DeckImportStaleReasons.DeckFingerprint));
                }

                var plan = await builder.BuildAsync(request.Mode, source, deck.Format, content, attempt.Transaction, token);
                if (!string.Equals(plan.Preview.PreviewFingerprint, request.PreviewFingerprint, StringComparison.Ordinal))
                {
                    return DeckAttemptResult<ApplyAnswer>.RolledBack(new ApplyAnswer.Stale(DeckImportStaleReasons.PreviewFingerprint));
                }

                if (!plan.Preview.Complete)
                {
                    return DeckAttemptResult<ApplyAnswer>.RolledBack(new ApplyAnswer.Incomplete(plan.Preview));
                }

                if (!await LockReferencesAsync(resolver, attempt, plan, content, token))
                {
                    return DeckAttemptResult<ApplyAnswer>.RolledBack(new ApplyAnswer.Stale(DeckImportStaleReasons.CatalogReference));
                }

                await attempt.FaultAsync(DeckConstructionFaultPoint.AfterCatalogLocks, token);
                await DeckImportWriter.WriteAsync(
                    context,
                    deckId,
                    request.Mode,
                    plan,
                    content,
                    DeckConstructionStore.Now(time),
                    token);
                return DeckAttemptResult<ApplyAnswer>.Committed(new ApplyAnswer.Applied(plan.Preview.MutationSummary));
            },
            cancellationToken);

        var answer = run.End switch
        {
            DeckMutationEnd.DeadlockedTwice => new ApplyAnswer.Stale(DeckImportStaleReasons.Deadlock),
            DeckMutationEnd.CatalogReferenceViolated => new ApplyAnswer.Stale(DeckImportStaleReasons.CatalogReference),
            _ => run.Value!
        };
        var elapsed = Elapsed(started);
        switch (answer)
        {
            case ApplyAnswer.Applied applied:
                {
                    var summary = applied.Summary;
                    DiagnosticEvents.DeckImportApplied(
                        logger,
                        "apply",
                        modeToken,
                        summary.EntriesToInsert + summary.CommandersToInsert,
                        summary.EntriesToUpdate,
                        summary.EntriesToDelete + summary.CommandersToDelete,
                        elapsed);
                    Retried(run.Retried, "committed", elapsed);
                    var workspace = await workspaces.ReadAsync(ownerId, deckId, cancellationToken);
                    return workspace is null
                        ? new DeckImportApplyOutcome.NotFound()
                        : new DeckImportApplyOutcome.Applied(workspace, summary);
                }

            case ApplyAnswer.Stale stale:
                DiagnosticEvents.DeckImportStale(logger, "apply", modeToken, stale.Reason, elapsed);
                Retried(run.Retried, "stale", elapsed);
                return new DeckImportApplyOutcome.Stale();
            case ApplyAnswer.Incomplete incomplete:
                DiagnosticEvents.DeckImportIncomplete(
                    logger,
                    "apply",
                    modeToken,
                    DeckImportPreviewBuilder.Counts(incomplete.Preview).Errors,
                    elapsed);
                return new DeckImportApplyOutcome.Incomplete(incomplete.Preview);
            default:
                return new DeckImportApplyOutcome.NotFound();
        }

        void Retried(bool retried, string outcome, double elapsedMs)
        {
            if (retried)
            {
                DiagnosticEvents.DeckConstructionDeadlockRetried(
                    logger,
                    DeckMutationKindTokens.ToToken(DeckMutationKind.ImportApply),
                    outcome,
                    elapsedMs);
            }
        }
    }

    /// <summary>
    /// Takes the catalog key-share locks for every Oracle card and print the plan writes or
    /// the deck already references; false when one is gone.
    /// </summary>
    public static async Task<bool> LockReferencesAsync(
        ICatalogImportResolver resolver,
        DeckMutationAttempt attempt,
        DeckImportPlan plan,
        DeckContent current,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(attempt);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(current);
        var locks = await resolver.LockReferencesAsync(
            [.. plan.OracleCardIds.Concat(current.OracleCardIds).Distinct()],
            [.. plan.PrintIds.Concat(current.PrintIds).Distinct()],
            attempt.Transaction,
            cancellationToken);
        return locks.AllPresent;
    }

    /// <summary>
    /// Emits the previewed event for a preview built from <paramref name="source"/>, with the
    /// milliseconds the preview took to build.
    /// </summary>
    public static void Previewed(ILogger logger, DeckImportPreview preview, string source, double elapsedMs)
    {
        ArgumentNullException.ThrowIfNull(preview);
        var (errors, warnings) = DeckImportPreviewBuilder.Counts(preview);
        DiagnosticEvents.DeckImportPreviewed(
            logger,
            DeckImportModeTokens.ToToken(preview.Mode),
            source,
            preview.Complete,
            preview.Rows.Count,
            errors,
            warnings,
            elapsedMs);
    }

    public static double Elapsed(long started) => Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    private abstract record ApplyAnswer
    {
        public sealed record NotFound : ApplyAnswer;

        public sealed record Stale(string Reason) : ApplyAnswer;

        public sealed record Incomplete(DeckImportPreview Preview) : ApplyAnswer;

        public sealed record Applied(DeckImportMutationSummary Summary) : ApplyAnswer;
    }
}
