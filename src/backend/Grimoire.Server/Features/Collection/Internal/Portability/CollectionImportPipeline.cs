using System.Data;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Grimoire.Server.Features.Collection.Internal.Portability;

/// <summary>How an import apply ends.</summary>
internal abstract record CollectionImportApplyOutcome
{
    private CollectionImportApplyOutcome()
    {
    }

    /// <summary>The provider's write committed, or changed nothing.</summary>
    public sealed record Applied(CollectionImportApplied Result) : CollectionImportApplyOutcome;

    /// <summary>
    /// The rebuilt plan differs from the one the owner confirmed, or a planned print is gone.
    /// <paramref name="Reason"/> is the refusal event's token; the wire omits it.
    /// </summary>
    public sealed record Stale(string Reason) : CollectionImportApplyOutcome;

    /// <summary>The rebuilt plan matches but cannot be applied.</summary>
    public sealed record Incomplete(CollectionImportPlan Plan) : CollectionImportApplyOutcome;

    /// <summary>The second deadlock.</summary>
    public sealed record Conflict : CollectionImportApplyOutcome;

    /// <summary>The collection gate failed inside the apply.</summary>
    public sealed record Unavailable(CollectionState State) : CollectionImportApplyOutcome;
}

/// <summary>
/// Preview and apply for every import format (design Decision 14). A preview plans the file in
/// one read-only <c>REPEATABLE READ</c> transaction. An apply is one collection mutation under
/// the owner's lock, with the provider's mutation kind and kind token: it rebuilds the plan from
/// the re-uploaded file, holds every planned print <c>FOR KEY SHARE</c> in ascending id order (a
/// missing print is stale), compares the fingerprint (stale), then completeness (incomplete), and
/// only then lets the provider write. A write that changed nothing ends without committing.
/// </summary>
internal sealed class CollectionImportPipeline(
    IDbContextFactory<CollectionDbContext> contexts,
    ICatalogImportResolver catalog,
    ICollectionStateProbe probe,
    CollectionMutationNotifier notifier,
    ICollectionFaults faults,
    TimeProvider time,
    ILogger<CollectionImportPipeline> logger)
{
    private const string StaleOutcome = "stale";
    private const string IncompleteOutcome = "incomplete";
    private const string PreviewFingerprintReason = "preview_fingerprint";
    private const string CatalogReferenceReason = "catalog_reference";

    private readonly CollectionMutationRunner _runner = new(contexts, probe, notifier, faults, time, logger);

    public async Task<CollectionImportPlan> PreviewAsync(
        ICollectionImportProvider provider,
        ReadOnlyMemory<byte> file,
        string mode,
        string noAccountIds,
        Guid ownerId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(mode);
        ArgumentNullException.ThrowIfNull(noAccountIds);

        var started = time.GetTimestamp();
        CollectionImportPlan plan;
        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        {
            await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
            await context.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);
            plan = await provider.PlanAsync(
                new CollectionImportPlanInput(file, mode, noAccountIds, ownerId, _runner.Now()),
                context,
                transaction.GetDbTransaction(),
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        provider.LogPreviewed(plan, _runner.ElapsedMilliseconds(started));
        return plan;
    }

    public async Task<CollectionImportApplyOutcome> ApplyAsync(
        ICollectionImportProvider provider,
        ReadOnlyMemory<byte> file,
        string mode,
        string noAccountIds,
        string previewFingerprint,
        Guid ownerId,
        string transport,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(mode);
        ArgumentNullException.ThrowIfNull(noAccountIds);
        ArgumentNullException.ThrowIfNull(previewFingerprint);

        CollectionImportPlan? rebuilt = null;
        var started = time.GetTimestamp();
        var answers = new ImportAnswers(provider, _runner, () => rebuilt, started);
        return await _runner.RunAsync(ownerId, provider.MutationKind, provider.KindToken, transport, answers, async (context, attempt, ct) =>
        {
            var transaction = context.Database.CurrentTransaction?.GetDbTransaction()
                ?? throw new InvalidOperationException("The import apply runs inside the mutation transaction.");

            // Rebuild the plan (a plan only reads), then hold every planned print before any
            // collection row is touched.
            var plan = await provider.PlanAsync(new CollectionImportPlanInput(file, mode, noAccountIds, ownerId, _runner.Now()), context, transaction, ct);
            rebuilt = plan;
            await faults.AtAsync(CollectionFaultPoint.AfterPrintResolved, attempt, ct);
            if (plan.PrintIds.Count > 0)
            {
                var locks = await catalog.LockReferencesAsync([], [.. plan.PrintIds.Distinct().Order()], transaction, ct);
                if (locks.MissingPrintIds.Count > 0)
                {
                    return Done(new CollectionImportApplyOutcome.Stale(CatalogReferenceReason));
                }
            }

            // Stale before incomplete, both before any write.
            if (!string.Equals(plan.PreviewFingerprint, previewFingerprint, StringComparison.Ordinal))
            {
                return Done(new CollectionImportApplyOutcome.Stale(PreviewFingerprintReason));
            }

            if (!plan.Complete)
            {
                return Done(new CollectionImportApplyOutcome.Incomplete(plan));
            }

            var applied = await provider.WriteAsync(plan, context, ownerId, _runner.Now(), ct);
            await faults.AtAsync(CollectionFaultPoint.AfterInsert, attempt, ct);
            if (!applied.Changed)
            {
                provider.LogApplied(plan, applied, _runner.ElapsedMilliseconds(started));
                return Done(new CollectionImportApplyOutcome.Applied(applied));
            }

            return new CollectionMutationAttempt<CollectionImportApplyOutcome>.Commit((mutationStarted, _) =>
            {
                provider.LogApplied(plan, applied, _runner.ElapsedMilliseconds(mutationStarted));
                return Task.FromResult<CollectionImportApplyOutcome>(new CollectionImportApplyOutcome.Applied(applied));
            });
        }, cancellationToken);
    }

    private static CollectionMutationAttempt<CollectionImportApplyOutcome>.Done Done(CollectionImportApplyOutcome outcome) =>
        new(outcome);

    private sealed class ImportAnswers(
        ICollectionImportProvider provider,
        CollectionMutationRunner runner,
        Func<CollectionImportPlan?> rebuilt,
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

        private void Log(string outcome, string reason) =>
            provider.LogRefused(rebuilt(), outcome, reason, runner.ElapsedMilliseconds(started));
    }
}
